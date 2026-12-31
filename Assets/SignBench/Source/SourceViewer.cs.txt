using TMPro;
using UdonSharp;
using UnityEngine;
using UnityEngine.UI;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class SourceViewer : UdonSharpBehaviour
{
    [SerializeField] private TextAsset[] sources = null;
    [SerializeField] private TextMeshProUGUI titleText = null;
    [SerializeField] private TextMeshProUGUI bodyText = null;
    [SerializeField] private ScrollRect scrollRect = null;

    private int _file = 0;

    private void Start()
    {
        ShowFile(0);
    }

    public void NextFile()
    {
        ShowFile((_file + 1) % sources.Length);
    }

    public void PreviousFile()
    {
        ShowFile((_file + sources.Length - 1) % sources.Length);
    }

    private void ShowFile(int file)
    {
        _file = file;
        titleText.text = string.Format("{0}  {1}/{2}", sources[file].name, file + 1, sources.Length);
        bodyText.text = sources[file].text;
        scrollRect.normalizedPosition = new Vector2(0.0f, 1.0f);
    }
}
