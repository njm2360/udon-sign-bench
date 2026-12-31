using System;
using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class SignBench : UdonSharpBehaviour
{
    // SipHash uses the first 16 UTF-8 bytes as its key.
    private const string KEY = "0123456789abcdef";
    private const int MAX_LOG_LINES = 30;
    // JSON key of the id list that patterns 5 and 6 replace with a bitmap.
    private const string ID_LIST_KEY = "\"l_achieve\"";

    [SerializeField] private Base64Url base64Url = null;
    [SerializeField] private Deflater deflater = null;
    [SerializeField] private HmacSha256 hmacSha256 = null;
    [SerializeField] private HmacSha256Fast hmacSha256Fast = null;
    [SerializeField] private SipHash24 sipHash24 = null;
    [SerializeField] private IdBitmap idBitmap = null;

    [SerializeField] private TextAsset jsonAsset = null;
    // A save URL whose data parameter is the JSON in base64url. When empty, jsonAsset is used.
    [SerializeField] private TMP_InputField urlInput = null;
    [SerializeField] private TextMeshProUGUI logText = null;
    [SerializeField] private Slider iterationsSlider = null;
    [SerializeField] private TextMeshProUGUI iterationsLabel = null;
    // Number of hash-chain candidates deflate tries.
    [SerializeField] private Slider chainSlider = null;
    [SerializeField] private TextMeshProUGUI chainLabel = null;
    [SerializeField] private Toggle hmacFastToggle = null;

    private int _iterations = 1;
    private int _chainDepth = 1;
    private bool _hmacFast = false;

    private bool _running = false;
    private int _pattern = 0;
    private string _title = "";
    // Items to run; 0-11 are items a-l.
    private int[] _sequence = null;
    private int _sequenceIndex = 0;
    private int _iteration = 0;
    private double _elapsed = 0.0;
    private double _totalMs = 0.0;
    private string _logLines = "";
    private int _logLineCount = 0;

    private string _json = null;
    private byte[] _hmacKey = null;
    private byte[] _sipKey = null;

    private string _base64Json = null;
    private byte[] _deflated = null;
    private string _base64Deflated = null;
    private string _hash = null;

    // The JSON that _ids, _jsonBeforeIdList and _jsonAfterIdList were taken from.
    private string _idListSource = null;
    private int[] _ids = null;
    private string _jsonBeforeIdList = null;
    private string _jsonAfterIdList = null;
    // Set by ParseIdList: positions of the brackets of the id list.
    private int _idListStart = 0;
    private int _idListEnd = 0;
    private byte[] _bitmap = null;
    private string _base64Bitmap = null;
    private string _bitmapJson = null;
    private string _base64BitmapJson = null;

    // 1: base64url + HMAC, 2: deflate + base64url + HMAC, 3: base64url + SipHash, 4: deflate + base64url + SipHash,
    // 5: bitmap + base64url + HMAC, 6: bitmap + base64url + SipHash,
    // 7: bitmap + base64url + SipHash over the JSON bytes instead of the base64url string
    public void StartPattern(int pattern)
    {
        if (_running || !Prepare(pattern))
        {
            return;
        }

        _running = true;
        _sequenceIndex = 0;
        _iteration = 0;
        _elapsed = 0.0;
        _totalMs = 0.0;
        _iterations = Mathf.Max(1, Mathf.RoundToInt(iterationsSlider.value));

        AppendLogLine(string.Format("[{0}] {1} n={2} chain={3}", pattern, _title, _iterations, _chainDepth));
        Debug.Log(string.Format("[SignBench] start pattern={0} n={1} chain={2} hmac={3} key={4}",
                                pattern, _iterations, _chainDepth, _hmacFast ? "fast" : "plain", KEY));
        SendCustomEventDelayedFrames(nameof(_Step), 1);
    }

    // Reads the settings and the input for pattern. Returns false when the pattern cannot run.
    private bool Prepare(int pattern)
    {
        _hmacFast = hmacFastToggle.isOn;
        string hmacName = _hmacFast ? "HMAC fast" : "HMAC";

        if (pattern == 1)
        {
            _sequence = new int[] { 0, 3 };
            _title = "base64url + " + hmacName;
        }
        else if (pattern == 2)
        {
            _sequence = new int[] { 1, 2, 4 };
            _title = "deflate + base64url + " + hmacName;
        }
        else if (pattern == 3)
        {
            _sequence = new int[] { 0, 5 };
            _title = "base64url + SipHash";
        }
        else if (pattern == 4)
        {
            _sequence = new int[] { 1, 2, 6 };
            _title = "deflate + base64url + SipHash";
        }
        else if (pattern == 5)
        {
            _sequence = new int[] { 7, 8, 9 };
            _title = "bitmap + base64url + " + hmacName;
        }
        else if (pattern == 6)
        {
            _sequence = new int[] { 7, 8, 10 };
            _title = "bitmap + base64url + SipHash";
        }
        else if (pattern == 7)
        {
            _sequence = new int[] { 7, 8, 11 };
            _title = "bitmap + base64url + SipHash raw";
        }
        else
        {
            return false;
        }

        _json = jsonAsset.text;
        string url = urlInput.text.Trim();
        if (url.Length > 0)
        {
            _json = DecodeDataParameter(url);
            if (_json == null)
            {
                AppendLogLine(string.Format("[{0}] data= not found in the URL", pattern));
                return false;
            }
        }
        _hmacKey = GetUtf8Bytes(KEY);
        _sipKey = new byte[16];
        Buffer.BlockCopy(_hmacKey, 0, _sipKey, 0, Mathf.Min(16, _hmacKey.Length));
        _chainDepth = Mathf.Max(1, Mathf.RoundToInt(chainSlider.value));

        if (pattern >= 5 && !PrepareIdList())
        {
            AppendLogLine(string.Format("[{0}] {1} list not found", pattern, ID_LIST_KEY));
            return false;
        }

        _pattern = pattern;
        return true;
    }

    // Returns null when url has no data parameter in base64url.
    private string DecodeDataParameter(string url)
    {
        int query = url.IndexOf("?");
        if (query < 0)
        {
            return null;
        }
        int start = url.IndexOf("data=", query);
        if (start < 0)
        {
            return null;
        }
        start = start + 5;
        int end = url.IndexOf("&", start);
        if (end < 0)
        {
            end = url.Length;
        }
        return base64Url.Decode(url.Substring(start, end - start));
    }

    // Splits _json around the id list. The bit positions come from the id list of jsonAsset.
    private bool PrepareIdList()
    {
        if (!idBitmap.HasTable())
        {
            int[] tableIds = ParseIdList(jsonAsset.text);
            if (tableIds == null)
            {
                return false;
            }
            idBitmap.SetTable(tableIds);
        }

        // Parsing takes time in Udon, so it is skipped while the input is unchanged.
        if (_json == _idListSource)
        {
            return true;
        }

        int[] ids = ParseIdList(_json);
        if (ids == null)
        {
            return false;
        }
        _ids = ids;
        _jsonBeforeIdList = _json.Substring(0, _idListStart);
        _jsonAfterIdList = _json.Substring(_idListEnd + 1);
        _idListSource = _json;

        int missing = idBitmap.CountIdsNotInTable(ids);
        if (missing > 0)
        {
            AppendLogLine(string.Format("{0} ids not in table", missing));
        }
        return true;
    }

    // Returns null when json has no list of integers under ID_LIST_KEY.
    private int[] ParseIdList(string json)
    {
        int keyPosition = json.IndexOf(ID_LIST_KEY);
        if (keyPosition < 0)
        {
            return null;
        }
        int start = json.IndexOf("[", keyPosition);
        if (start < 0)
        {
            return null;
        }
        int end = json.IndexOf("]", start);
        if (end < 0)
        {
            return null;
        }

        string body = json.Substring(start + 1, end - start - 1).Trim();
        int[] ids = new int[0];
        if (body.Length > 0)
        {
            string[] parts = body.Split(new char[] { ',' });
            ids = new int[parts.Length];
            for (int i = 0; i < parts.Length; i++)
            {
                int id;
                if (!int.TryParse(parts[i], out id))
                {
                    return null;
                }
                ids[i] = id;
            }
        }

        _idListStart = start;
        _idListEnd = end;
        return ids;
    }

    private void Start()
    {
        OnSliderChanged();
    }

    // Called from the sliders' onValueChanged.
    public void OnSliderChanged()
    {
        iterationsLabel.text = string.Format("n {0}", Mathf.RoundToInt(iterationsSlider.value));
        chainLabel.text = string.Format("deflate chain {0}", Mathf.RoundToInt(chainSlider.value));
    }

    // Runs one item once per call; Udon halts an event that runs longer than 10 seconds.
    public void _Step()
    {
        int item = _sequence[_sequenceIndex];
        double startTime = Time.realtimeSinceStartupAsDouble;
        RunItem(item);
        _elapsed = _elapsed + (Time.realtimeSinceStartupAsDouble - startTime);
        _iteration = _iteration + 1;

        if (_iteration >= _iterations)
        {
            ReportItem(item);
            _sequenceIndex = _sequenceIndex + 1;
            _iteration = 0;
            _elapsed = 0.0;
        }

        if (_sequenceIndex < _sequence.Length)
        {
            SendCustomEventDelayedFrames(nameof(_Step), 1);
            return;
        }

        // data: length of the base64url string that goes into the URL.
        int dataLength;
        if (_pattern == 1 || _pattern == 3)
        {
            dataLength = _base64Json.Length;
        }
        else if (_pattern == 2 || _pattern == 4)
        {
            dataLength = _base64Deflated.Length;
        }
        else
        {
            dataLength = _base64BitmapJson.Length;
        }
        AppendLogLine(string.Format("total {0:F3} ms  data {1} chars", _totalMs, dataLength));
        Debug.Log(string.Format("[SignBench] total pattern={0} ms={1:F3} data={2}", _pattern, _totalMs, dataLength));
        _running = false;
    }

    private void RunItem(int item)
    {
        if (item == 0)
        {
            _base64Json = base64Url.Encode(_json);
        }
        else if (item == 1)
        {
            _deflated = deflater.Deflate(GetUtf8Bytes(_json), _chainDepth);
        }
        else if (item == 2)
        {
            _base64Deflated = base64Url.EncodeBytes(_deflated);
        }
        else if (item == 3)
        {
            _hash = ComputeHmac(_base64Json);
        }
        else if (item == 4)
        {
            _hash = ComputeHmac(_base64Deflated);
        }
        else if (item == 5)
        {
            _hash = ComputeSipHash(_base64Json);
        }
        else if (item == 6)
        {
            _hash = ComputeSipHash(_base64Deflated);
        }
        else if (item == 7)
        {
            _bitmap = idBitmap.Build(_ids);
            _base64Bitmap = base64Url.EncodeBytes(_bitmap);
            _bitmapJson = _jsonBeforeIdList + "\"" + _base64Bitmap + "\"" + _jsonAfterIdList;
        }
        else if (item == 8)
        {
            _base64BitmapJson = base64Url.Encode(_bitmapJson);
        }
        else if (item == 9)
        {
            _hash = ComputeHmac(_base64BitmapJson);
        }
        else if (item == 10)
        {
            _hash = ComputeSipHash(_base64BitmapJson);
        }
        else
        {
            _hash = ComputeSipHash(_bitmapJson);
        }
    }

    private string ComputeHmac(string message)
    {
        if (_hmacFast)
        {
            return hmacSha256Fast.ComputeHex(_hmacKey, message);
        }
        return hmacSha256.ComputeHex(_hmacKey, message);
    }

    private string ComputeSipHash(string message)
    {
        return string.Format("{0:x16}", sipHash24.Compute(_sipKey, GetUtf8Bytes(message)));
    }

    private void ReportItem(int item)
    {
        double ms = _elapsed * 1000.0 / _iteration;
        _totalMs = _totalMs + ms;
        int jsonLength = GetUtf8Bytes(_json).Length;

        string label;
        int inputLength;
        int outputLength;
        string value;

        if (item == 0)
        {
            label = "a base64url(json)";
            inputLength = jsonLength;
            outputLength = _base64Json.Length;
            value = _base64Json;
        }
        else if (item == 1)
        {
            label = "b deflate(json)";
            inputLength = jsonLength;
            outputLength = _deflated.Length;
            value = base64Url.EncodeBytes(_deflated);
        }
        else if (item == 2)
        {
            label = "c base64url(deflate)";
            inputLength = _deflated.Length;
            outputLength = _base64Deflated.Length;
            value = _base64Deflated;
        }
        else if (item == 3)
        {
            label = "d hmac(a)";
            inputLength = _base64Json.Length;
            outputLength = 32;
            value = _hash;
        }
        else if (item == 4)
        {
            label = "e hmac(c)";
            inputLength = _base64Deflated.Length;
            outputLength = 32;
            value = _hash;
        }
        else if (item == 5)
        {
            label = "f siphash(a)";
            inputLength = _base64Json.Length;
            outputLength = 8;
            value = _hash;
        }
        else if (item == 6)
        {
            label = "g siphash(c)";
            inputLength = _base64Deflated.Length;
            outputLength = 8;
            value = _hash;
        }
        else if (item == 7)
        {
            label = "h bitmap(ids)";
            inputLength = _ids.Length;
            outputLength = _bitmap.Length;
            value = _base64Bitmap;
        }
        else if (item == 8)
        {
            label = "i base64url(json+h)";
            inputLength = GetUtf8Bytes(_bitmapJson).Length;
            outputLength = _base64BitmapJson.Length;
            value = _base64BitmapJson;
        }
        else if (item == 9)
        {
            label = "j hmac(i)";
            inputLength = _base64BitmapJson.Length;
            outputLength = 32;
            value = _hash;
        }
        else if (item == 10)
        {
            label = "k siphash(i)";
            inputLength = _base64BitmapJson.Length;
            outputLength = 8;
            value = _hash;
        }
        else
        {
            label = "l siphash(json+h)";
            inputLength = GetUtf8Bytes(_bitmapJson).Length;
            outputLength = 8;
            value = _hash;
        }

        AppendLogLine(string.Format("{0} {1:F3} ms  {2} -> {3}", label, ms, inputLength, outputLength));
        Debug.Log(string.Format("[SignBench] {0} ms={1:F3} in={2} out={3} value={4}",
                                label, ms, inputLength, outputLength, value));
    }

    private void AppendLogLine(string line)
    {
        _logLines = _logLines + line + "\n";
        _logLineCount = _logLineCount + 1;
        while (_logLineCount > MAX_LOG_LINES)
        {
            _logLines = _logLines.Substring(_logLines.IndexOf('\n') + 1);
            _logLineCount = _logLineCount - 1;
        }
        logText.text = _logLines;
    }
    private byte[] GetUtf8Bytes(string text)
    {
        return System.Text.Encoding.UTF8.GetBytes(text);
    }
}
