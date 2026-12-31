using System;
using UdonSharp;
using UnityEngine;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class Deflater : UdonSharpBehaviour
{
    // RFC 1951 3.2.5: length codes 257-285 and distance codes 0-29.
    private int[] lengthBase = new int[] {
        3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31,
        35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258
    };
    private int[] lengthExtraBits = new int[] {
        0, 0, 0, 0, 0, 0, 0, 0, 1, 1, 1, 1, 2, 2, 2, 2,
        3, 3, 3, 3, 4, 4, 4, 4, 5, 5, 5, 5, 0
    };
    private int[] distanceBase = new int[] {
        1, 2, 3, 4, 5, 7, 9, 13, 17, 25, 33, 49, 65, 97, 129, 193,
        257, 385, 513, 769, 1025, 1537, 2049, 3073, 4097, 6145, 8193, 12289, 16385, 24577
    };
    private int[] distanceExtraBits = new int[] {
        0, 0, 0, 0, 1, 1, 2, 2, 3, 3, 4, 4, 5, 5, 6, 6,
        7, 7, 8, 8, 9, 9, 10, 10, 11, 11, 12, 12, 13, 13
    };

    // Values written LSB-first. Huffman codes are bit-reversed; length entries include the extra bits.
    private int[] _literalBits = null;
    private int[] _literalBitCount = null;
    private int[] _lengthBits = null;
    private int[] _lengthBitCount = null;
    private int[] _distanceCodeBits = null;
    // Code of distance d: [d - 1] if d <= 256, else [256 + ((d - 1) >> 7)].
    private int[] _distanceCode = null;

    private void Start()
    {
        BuildDeflateTables();
    }

    private void BuildDeflateTables()
    {
        _literalBits = new int[256];
        _literalBitCount = new int[256];
        for (int literal = 0; literal < 256; literal++)
        {
            if (literal < 144)
            {
                _literalBits[literal] = ReverseBits(0x30 + literal, 8);
                _literalBitCount[literal] = 8;
            }
            else
            {
                _literalBits[literal] = ReverseBits(0x190 + literal - 144, 9);
                _literalBitCount[literal] = 9;
            }
        }

        _lengthBits = new int[259];
        _lengthBitCount = new int[259];
        for (int code = 0; code < 29; code++)
        {
            // 257-279: 7 bits from 0000000. 280-287: 8 bits from 11000000.
            int huffman = (code < 23) ? ReverseBits(code + 1, 7) : ReverseBits(0xC0 + code - 23, 8);
            int huffmanBitCount = (code < 23) ? 7 : 8;
            int lastLength = (code < 28) ? lengthBase[code + 1] - 1 : 258;

            for (int length = lengthBase[code]; length <= lastLength; length++)
            {
                _lengthBits[length] = huffman | ((length - lengthBase[code]) << huffmanBitCount);
                _lengthBitCount[length] = huffmanBitCount + lengthExtraBits[code];
            }
        }

        _distanceCodeBits = new int[30];
        _distanceCode = new int[512];
        for (int code = 0; code < 30; code++)
        {
            _distanceCodeBits[code] = ReverseBits(code, 5);

            int first = distanceBase[code] - 1;
            int end = first + (1 << distanceExtraBits[code]);
            if (code < 16)
            {
                for (int d = first; d < end; d++)
                {
                    _distanceCode[d] = code;
                }
            }
            else
            {
                // Ranges of codes >= 16 are aligned to multiples of 128.
                for (int d = first >> 7; d < (end >> 7); d++)
                {
                    _distanceCode[256 + d] = code;
                }
            }
        }
    }

    private int ReverseBits(int value, int bitCount)
    {
        int result = 0;
        for (int i = 0; i < bitCount; i++)
        {
            result = (result << 1) | ((value >> i) & 1);
        }
        return result;
    }

    // Raw deflate (RFC 1951), one fixed-Huffman block.
    // Matches are found with a 3-byte hash table; up to chainDepth candidates are tried, newest first.
    public byte[] Deflate(byte[] data, int chainDepth)
    {
        int n = data.Length;

        // int[] avoids a byte-to-int conversion on every read.
        int[] input = new int[n];
        for (int k = 0; k < n; k++)
        {
            input[k] = Convert.ToInt32(data[k]);
        }

        // A literal takes at most 9 bits, and a match is never longer than the same bytes as literals.
        byte[] output = new byte[n + (n >> 3) + 16];
        int outPos = 0;

        // BFINAL = 1, BTYPE = 01
        int bitBuffer = 3;
        int bitCount = 3;

        // Stored as position + 1; 0 means empty. prev[p] is the previous position with the same hash as p.
        int[] head = new int[32768];
        int[] prev = new int[n];
        // The hash at p depends only on input[p..p+2]; older bytes fall off the 15-bit mask.
        int hash = 0;
        if (n >= 2)
        {
            hash = (input[0] << 5) ^ input[1];
        }
        int hashEnd = n - 2;

        int pos = 0;
        while (pos < n)
        {
            int matchLength = 0;
            int matchDistance = 0;

            if (pos < hashEnd)
            {
                hash = ((hash << 5) ^ input[pos + 2]) & 32767;
                int candidate = head[hash] - 1;
                prev[pos] = head[hash];
                head[hash] = pos + 1;

                int maxLength = n - pos;
                if (maxLength > 258)
                {
                    maxLength = 258;
                }

                int depth = 0;
                while (candidate >= 0 && depth < chainDepth && pos - candidate <= 32768)
                {
                    // Skip candidates that cannot beat the current best.
                    if (input[candidate + matchLength] == input[pos + matchLength])
                    {
                        int length = 0;
                        while (length < maxLength && input[candidate + length] == input[pos + length])
                        {
                            length = length + 1;
                        }
                        if (length > matchLength)
                        {
                            matchLength = length;
                            matchDistance = pos - candidate;
                            if (length >= maxLength)
                            {
                                break;
                            }
                        }
                    }
                    candidate = prev[candidate] - 1;
                    depth = depth + 1;
                }
            }

            if (matchLength >= 3)
            {
                bitBuffer = bitBuffer | (_lengthBits[matchLength] << bitCount);
                bitCount = bitCount + _lengthBitCount[matchLength];
                while (bitCount >= 8)
                {
                    output[outPos] = Convert.ToByte(bitBuffer & 255);
                    outPos = outPos + 1;
                    bitBuffer = bitBuffer >> 8;
                    bitCount = bitCount - 8;
                }

                int distanceCode = (matchDistance <= 256)
                    ? _distanceCode[matchDistance - 1]
                    : _distanceCode[256 + ((matchDistance - 1) >> 7)];
                bitBuffer = bitBuffer
                          | (_distanceCodeBits[distanceCode] << bitCount)
                          | ((matchDistance - distanceBase[distanceCode]) << (bitCount + 5));
                bitCount = bitCount + 5 + distanceExtraBits[distanceCode];
                while (bitCount >= 8)
                {
                    output[outPos] = Convert.ToByte(bitBuffer & 255);
                    outPos = outPos + 1;
                    bitBuffer = bitBuffer >> 8;
                    bitCount = bitCount - 8;
                }

                // Insert the positions inside the match too.
                int matchEnd = pos + matchLength;
                pos = pos + 1;
                while (pos < matchEnd)
                {
                    if (pos < hashEnd)
                    {
                        hash = ((hash << 5) ^ input[pos + 2]) & 32767;
                        prev[pos] = head[hash];
                        head[hash] = pos + 1;
                    }
                    pos = pos + 1;
                }
            }
            else
            {
                int literal = input[pos];
                bitBuffer = bitBuffer | (_literalBits[literal] << bitCount);
                bitCount = bitCount + _literalBitCount[literal];
                while (bitCount >= 8)
                {
                    output[outPos] = Convert.ToByte(bitBuffer & 255);
                    outPos = outPos + 1;
                    bitBuffer = bitBuffer >> 8;
                    bitCount = bitCount - 8;
                }
                pos = pos + 1;
            }
        }

        // End of block (code 256): 7 zero bits.
        bitCount = bitCount + 7;
        while (bitCount > 0)
        {
            output[outPos] = Convert.ToByte(bitBuffer & 255);
            outPos = outPos + 1;
            bitBuffer = bitBuffer >> 8;
            bitCount = bitCount - 8;
        }

        byte[] result = new byte[outPos];
        Buffer.BlockCopy(output, 0, result, 0, outPos);
        return result;
    }
}
