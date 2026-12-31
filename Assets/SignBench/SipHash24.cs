using System;
using UdonSharp;
using UnityEngine;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class SipHash24 : UdonSharpBehaviour
{
    // SipHash-2-4, 64-bit output. key is 16 bytes.
    // Relies on Udon's ulong addition wrapping on overflow, and on the platform being little-endian.
    public ulong Compute(byte[] key, byte[] data)
    {
        ulong k0 = BitConverter.ToUInt64(key, 0);
        ulong k1 = BitConverter.ToUInt64(key, 8);

        ulong v0 = k0 ^ 0x736f6d6570736575UL;
        ulong v1 = k1 ^ 0x646f72616e646f6dUL;
        ulong v2 = k0 ^ 0x6c7967656e657261UL;
        ulong v3 = k1 ^ 0x7465646279746573UL;

        // The bytes become 64-bit words in one call; reading them one by one would cost most of the block time.
        // The last word holds the remaining bytes, with the low 8 bits of the length in its top byte.
        int length = data.Length;
        int last = length >> 3;
        ulong[] words = new ulong[last + 1];
        Buffer.BlockCopy(data, 0, words, 0, length);
        words[last] = words[last] | (Convert.ToUInt64(length & 255) << 56);

        int i = 0;
        while (i <= last)
        {
            ulong m = words[i];
            v3 = v3 ^ m;

            // Two rounds, written out to avoid a loop counter.
            v0 = v0 + v1;
            v1 = ((v1 << 13) | (v1 >> 51)) ^ v0;
            v0 = (v0 << 32) | (v0 >> 32);
            v2 = v2 + v3;
            v3 = ((v3 << 16) | (v3 >> 48)) ^ v2;
            v0 = v0 + v3;
            v3 = ((v3 << 21) | (v3 >> 43)) ^ v0;
            v2 = v2 + v1;
            v1 = ((v1 << 17) | (v1 >> 47)) ^ v2;
            v2 = (v2 << 32) | (v2 >> 32);

            v0 = v0 + v1;
            v1 = ((v1 << 13) | (v1 >> 51)) ^ v0;
            v0 = (v0 << 32) | (v0 >> 32);
            v2 = v2 + v3;
            v3 = ((v3 << 16) | (v3 >> 48)) ^ v2;
            v0 = v0 + v3;
            v3 = ((v3 << 21) | (v3 >> 43)) ^ v0;
            v2 = v2 + v1;
            v1 = ((v1 << 17) | (v1 >> 47)) ^ v2;
            v2 = (v2 << 32) | (v2 >> 32);

            v0 = v0 ^ m;
            i = i + 1;
        }

        v2 = v2 ^ 255UL;
        int round = 0;
        while (round < 4)
        {
            v0 = v0 + v1;
            v1 = ((v1 << 13) | (v1 >> 51)) ^ v0;
            v0 = (v0 << 32) | (v0 >> 32);
            v2 = v2 + v3;
            v3 = ((v3 << 16) | (v3 >> 48)) ^ v2;
            v0 = v0 + v3;
            v3 = ((v3 << 21) | (v3 >> 43)) ^ v0;
            v2 = v2 + v1;
            v1 = ((v1 << 17) | (v1 >> 47)) ^ v2;
            v2 = (v2 << 32) | (v2 >> 32);
            round = round + 1;
        }

        return v0 ^ v1 ^ v2 ^ v3;
    }
}
