using System;
using UdonSharp;
using UnityEngine;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class HmacSha256 : UdonSharpBehaviour
{
    // 32-bit words are kept in ulong and masked after each addition.
    private const ulong MASK = 0xFFFFFFFF;

    private ulong[] _initialState = new ulong[] {
        0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a,
        0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19
    };

    private ulong[] _roundConstants = new ulong[] {
        0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5,
        0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
        0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3,
        0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
        0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc,
        0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
        0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7,
        0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
        0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13,
        0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
        0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3,
        0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
        0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5,
        0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
        0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208,
        0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2
    };

    // Returns the MAC as 64 lowercase hex characters.
    public string ComputeHex(byte[] key, string message)
    {
        byte[] data = System.Text.Encoding.UTF8.GetBytes(message);

        if (key.Length > 64)
        {
            key = Sha256(key);
        }
        byte[] blockKey = new byte[64];
        Buffer.BlockCopy(key, 0, blockKey, 0, key.Length);

        byte[] inner = new byte[64 + data.Length];
        byte[] outer = new byte[64 + 32];
        for (int i = 0; i < 64; i++)
        {
            int b = Convert.ToInt32(blockKey[i]);
            inner[i] = Convert.ToByte(b ^ 0x36);
            outer[i] = Convert.ToByte(b ^ 0x5C);
        }
        Buffer.BlockCopy(data, 0, inner, 64, data.Length);
        Buffer.BlockCopy(Sha256(inner), 0, outer, 64, 32);

        byte[] digest = Sha256(outer);
        string hex = "";
        for (int i = 0; i < 32; i++)
        {
            hex = hex + string.Format("{0:x2}", digest[i]);
        }
        return hex;
    }

    private byte[] Sha256(byte[] data)
    {
        // Padding: 0x80, zeros, then the bit length as a 64-bit big-endian integer.
        int length = data.Length;
        int paddedLength = ((length + 8) / 64 + 1) * 64;
        byte[] padded = new byte[paddedLength];
        Buffer.BlockCopy(data, 0, padded, 0, length);
        padded[length] = 0x80;
        ulong bitLength = Convert.ToUInt64(length) * 8;
        for (int i = 0; i < 8; i++)
        {
            padded[paddedLength - 1 - i] = Convert.ToByte((bitLength >> (8 * i)) & 255);
        }

        ulong[] state = new ulong[8];
        _initialState.CopyTo(state, 0);
        ulong[] w = new ulong[64];

        for (int offset = 0; offset < paddedLength; offset += 64)
        {
            for (int t = 0; t < 16; t++)
            {
                int p = offset + t * 4;
                w[t] = (Convert.ToUInt64(padded[p]) << 24)
                     | (Convert.ToUInt64(padded[p + 1]) << 16)
                     | (Convert.ToUInt64(padded[p + 2]) << 8)
                     | Convert.ToUInt64(padded[p + 3]);
            }
            for (int t = 16; t < 64; t++)
            {
                ulong x = w[t - 15];
                ulong y = w[t - 2];
                ulong s0 = RotateRight(x, 7) ^ RotateRight(x, 18) ^ (x >> 3);
                ulong s1 = RotateRight(y, 17) ^ RotateRight(y, 19) ^ (y >> 10);
                w[t] = (w[t - 16] + s0 + w[t - 7] + s1) & MASK;
            }

            ulong a = state[0];
            ulong b = state[1];
            ulong c = state[2];
            ulong d = state[3];
            ulong e = state[4];
            ulong f = state[5];
            ulong g = state[6];
            ulong h = state[7];

            for (int t = 0; t < 64; t++)
            {
                ulong sigma1 = RotateRight(e, 6) ^ RotateRight(e, 11) ^ RotateRight(e, 25);
                ulong choose = (e & f) ^ ((e ^ MASK) & g);
                ulong t1 = (h + sigma1 + choose + _roundConstants[t] + w[t]) & MASK;
                ulong sigma0 = RotateRight(a, 2) ^ RotateRight(a, 13) ^ RotateRight(a, 22);
                ulong majority = (a & b) ^ (a & c) ^ (b & c);
                ulong t2 = (sigma0 + majority) & MASK;

                h = g;
                g = f;
                f = e;
                e = (d + t1) & MASK;
                d = c;
                c = b;
                b = a;
                a = (t1 + t2) & MASK;
            }

            state[0] = (state[0] + a) & MASK;
            state[1] = (state[1] + b) & MASK;
            state[2] = (state[2] + c) & MASK;
            state[3] = (state[3] + d) & MASK;
            state[4] = (state[4] + e) & MASK;
            state[5] = (state[5] + f) & MASK;
            state[6] = (state[6] + g) & MASK;
            state[7] = (state[7] + h) & MASK;
        }

        byte[] digest = new byte[32];
        for (int i = 0; i < 8; i++)
        {
            digest[i * 4] = Convert.ToByte((state[i] >> 24) & 255);
            digest[i * 4 + 1] = Convert.ToByte((state[i] >> 16) & 255);
            digest[i * 4 + 2] = Convert.ToByte((state[i] >> 8) & 255);
            digest[i * 4 + 3] = Convert.ToByte(state[i] & 255);
        }
        return digest;
    }

    private ulong RotateRight(ulong value, int bits)
    {
        return ((value >> bits) | (value << (32 - bits))) & MASK;
    }
}
