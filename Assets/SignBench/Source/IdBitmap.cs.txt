using System;
using UdonSharp;
using UnityEngine;
using VRC.SDK3.Data;

// Packs a list of ids into one bit per id.
[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class IdBitmap : UdonSharpBehaviour
{
    private DataDictionary _positionById = null;
    private int _byteCount = 0;

    public bool HasTable()
    {
        return _positionById != null;
    }

    // The bit position of an id is its index in ids. Positions stay valid as long as new ids are only appended.
    public void SetTable(int[] ids)
    {
        _positionById = new DataDictionary();
        for (int i = 0; i < ids.Length; i++)
        {
            _positionById.SetValue(ids[i], i);
        }
        _byteCount = (ids.Length + 7) / 8;
    }

    public int CountIdsNotInTable(int[] ids)
    {
        int count = 0;
        for (int i = 0; i < ids.Length; i++)
        {
            if (!_positionById.ContainsKey(ids[i]))
            {
                count = count + 1;
            }
        }
        return count;
    }

    // Position p is bit (p & 7) of byte (p >> 3). Ids that are not in the table are skipped.
    public byte[] Build(int[] ids)
    {
        // int[] avoids a byte-to-int conversion on every update.
        int[] bits = new int[_byteCount];
        DataToken position;
        for (int i = 0; i < ids.Length; i++)
        {
            if (_positionById.TryGetValue(ids[i], TokenType.Int, out position))
            {
                int p = position.Int;
                bits[p >> 3] = bits[p >> 3] | (1 << (p & 7));
            }
        }

        byte[] result = new byte[_byteCount];
        for (int i = 0; i < _byteCount; i++)
        {
            result[i] = Convert.ToByte(bits[i]);
        }
        return result;
    }
}
