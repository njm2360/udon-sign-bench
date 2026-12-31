using System;
using UdonSharp;
using UnityEngine;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class Base64Url : UdonSharpBehaviour
{
    // No padding.
    public string Encode(string text)
    {
        return EncodeBytes(System.Text.Encoding.UTF8.GetBytes(text));
    }

    // Returns null when text cannot be base64url. Characters are not checked; an invalid one halts Udon.
    public string Decode(string text)
    {
        if (text.Length % 4 == 1)
        {
            return null;
        }
        string padded = text.Replace('-', '+').Replace('_', '/');
        padded = padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '=');
        return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(padded));
    }

    public string EncodeBytes(byte[] bytes)
    {
        return Convert.ToBase64String(bytes)
                      .Replace('+', '-')
                      .Replace('/', '_')
                      .TrimEnd('=');
    }
}
