// シーンに SignBench 一式を組み立てるエディタースクリプト。
// プロジェクトのコピーの Assets/Editor に置き、Unity のバッチモードから -executeMethod で呼ぶ。
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using TMPro;
using UdonSharp;
using UdonSharp.Compiler;
using UdonSharpEditor;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using VRC.Udon;

public static class SceneSetup
{
    const string ScenePath = "Assets/Scenes/VRCDefaultWorldScene.unity";
    const string Dir = "Assets/SignBench";
    const int ButtonCount = 7;
    // ソース表示パネルに出す順
    static readonly string[] SourceNames = { "SignBench", "SignBenchButton", "Base64Url", "HmacSha256", "HmacSha256Fast", "SipHash24", "Deflater", "IdBitmap", "SourceViewer" };

    public static void ImportTmp()
    {
        if (AssetDatabase.IsValidFolder("Assets/TextMesh Pro")) { EditorApplication.Exit(0); return; }
        AssetDatabase.importPackageCompleted += name => { AssetDatabase.Refresh(); EditorApplication.Exit(0); };
        AssetDatabase.importPackageFailed += (name, error) => { Debug.Log("SETUP import failed " + error); EditorApplication.Exit(4); };
        AssetDatabase.ImportPackage("Packages/com.unity.textmeshpro/Package Resources/TMP Essential Resources.unitypackage", false);
    }

    static void EnsureProgramAsset(string name)
    {
        string basePath = Dir + "/" + name;
        if (AssetDatabase.LoadAssetAtPath<UdonSharpProgramAsset>(basePath + ".asset") != null) return;
        var asset = ScriptableObject.CreateInstance<UdonSharpProgramAsset>();
        asset.sourceCsScript = AssetDatabase.LoadAssetAtPath<MonoScript>(basePath + ".cs");
        AssetDatabase.CreateAsset(asset, basePath + ".asset");
    }

    static void Place(RectTransform rt, float left, float top, float width, float height)
    {
        rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 1);
        rt.anchoredPosition = new Vector2(left, -top);
        rt.sizeDelta = new Vector2(width, height);
    }

    static GameObject CreateCanvas(string name, Transform parent, Vector2 size, float scale, Vector3 position, float yaw, bool interactive)
    {
        var go = new GameObject(name, typeof(Canvas));
        go.transform.SetParent(parent, false);
        go.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
        var rt = (RectTransform)go.transform;
        rt.sizeDelta = size;
        rt.localScale = Vector3.one * scale;
        rt.localPosition = position;
        rt.localRotation = Quaternion.Euler(0, yaw, 0);
        if (interactive)
        {
            go.AddComponent<GraphicRaycaster>();
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(size.x, size.y, 1);
            go.AddComponent<VRC.SDK3.Components.VRCUiShape>();
        }

        var bg = new GameObject("Background", typeof(Image));
        bg.transform.SetParent(go.transform, false);
        var brt = (RectTransform)bg.transform;
        brt.anchorMin = Vector2.zero; brt.anchorMax = Vector2.one; brt.offsetMin = Vector2.zero; brt.offsetMax = Vector2.zero;
        var img = bg.GetComponent<Image>();
        img.color = new Color(0, 0, 0, 0.85f);
        img.raycastTarget = false;
        return go;
    }

    static TextMeshProUGUI CreateText(string name, Transform parent, float fontSize, string text)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.fontSize = fontSize;
        tmp.alignment = TextAlignmentOptions.TopLeft;
        tmp.color = Color.white;
        tmp.enableWordWrapping = false;
        tmp.raycastTarget = false;
        tmp.text = text;
        return tmp;
    }

    static Slider CreateSlider(string name, Transform parent, int min, int max, int value, UdonBehaviour receiver)
    {
        var go = DefaultControls.CreateSlider(new DefaultControls.Resources());
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.Find("Background").GetComponent<Image>().color = new Color(0.35f, 0.35f, 0.35f);
        go.transform.Find("Fill Area/Fill").GetComponent<Image>().color = new Color(0.9f, 0.9f, 0.9f);
        var slider = go.GetComponent<Slider>();
        slider.wholeNumbers = true;
        slider.minValue = min;
        slider.maxValue = max;
        slider.value = value;
        UnityEventTools.AddStringPersistentListener(slider.onValueChanged, receiver.SendCustomEvent, "OnSliderChanged");
        return slider;
    }

    static Toggle CreateToggle(string name, Transform parent, string label, float left, float top)
    {
        var go = DefaultControls.CreateToggle(new DefaultControls.Resources());
        go.name = name;
        go.transform.SetParent(parent, false);
        Place((RectTransform)go.transform, left, top, 300, 40);
        Object.DestroyImmediate(go.transform.Find("Label").gameObject);
        var box = go.transform.Find("Background");
        Place((RectTransform)box, 0, 4, 32, 32);
        box.GetComponent<Image>().color = new Color(0.35f, 0.35f, 0.35f);
        var mark = box.Find("Checkmark");
        ((RectTransform)mark).sizeDelta = new Vector2(20, 20);
        mark.GetComponent<Image>().color = new Color(0.9f, 0.9f, 0.9f);
        var text = CreateText("Label", go.transform, 22, label);
        Place((RectTransform)text.transform, 44, 4, 250, 32);
        var toggle = go.GetComponent<Toggle>();
        toggle.isOn = false;
        return toggle;
    }

    static void CreateUiButton(Transform parent, string label, float left, float top, float width, UdonBehaviour receiver, string eventName)
    {
        var go = TMP_DefaultControls.CreateButton(new TMP_DefaultControls.Resources());
        go.name = eventName;
        go.transform.SetParent(parent, false);
        Place((RectTransform)go.transform, left, top, width, 40);
        var text = go.GetComponentInChildren<TextMeshProUGUI>();
        text.text = label;
        text.fontSize = 20;
        text.color = Color.black;
        UnityEventTools.AddStringPersistentListener(go.GetComponent<Button>().onClick, receiver.SendCustomEvent, eventName);
    }

    static T GetOrAdd<T>(GameObject go) where T : UdonSharpBehaviour
    {
        var c = go.GetComponent<T>();
        return c != null ? c : UdonSharpUndo.AddComponent<T>(go);
    }

    public static void Build()
    {
        // ワールド内で表示するソースを TextAsset として複製する
        Directory.CreateDirectory(Dir + "/Source");
        foreach (string name in SourceNames)
        {
            File.Copy(Dir + "/" + name + ".cs", Dir + "/Source/" + name + ".cs.txt", true);
        }
        AssetDatabase.Refresh();

        foreach (string name in SourceNames)
        {
            string path = Dir + "/" + name + ".cs";
            var script = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
            if (script.GetClass() == null)
            {
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                script = AssetDatabase.LoadAssetAtPath<MonoScript>(path);
                Debug.Log("SETUP reimported " + name + " class=" + script.GetClass()
                    + " type=" + System.Type.GetType(name + ", Assembly-CSharp"));
            }
        }
        foreach (string name in SourceNames) EnsureProgramAsset(name);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        typeof(UdonSharpProgramAsset).GetMethod("ClearProgramAssetCache", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);
        UdonSharpCompilerV1.CompileSync(new UdonSharpCompileOptions());
        AssetDatabase.SaveAssets();
        Debug.Log("SETUP hasError=" + UdonSharpProgramAsset.AnyUdonSharpScriptHasError());

        var scene = EditorSceneManager.OpenScene(ScenePath);

        var benchGo = GameObject.Find("SignBench");
        if (benchGo == null) benchGo = new GameObject("SignBench");
        benchGo.transform.position = Vector3.zero;
        benchGo.transform.rotation = Quaternion.identity;
        benchGo.transform.localScale = Vector3.one;
        for (int i = benchGo.transform.childCount - 1; i >= 0; i--)
        {
            Object.DestroyImmediate(benchGo.transform.GetChild(i).gameObject);
        }

        var bench = GetOrAdd<SignBench>(benchGo);
        var base64Url = GetOrAdd<Base64Url>(benchGo);
        var deflater = GetOrAdd<Deflater>(benchGo);
        var hmacSha256 = GetOrAdd<HmacSha256>(benchGo);
        var hmacSha256Fast = GetOrAdd<HmacSha256Fast>(benchGo);
        var idBitmap = GetOrAdd<IdBitmap>(benchGo);
        var sipHash24 = GetOrAdd<SipHash24>(benchGo);
        var benchUdon = UdonSharpEditorUtility.GetBackingUdonBehaviour(bench);

        // ビルド時に、記録済みのネットワークIDとコンポーネントの構成が食い違うとエラーになるので、SignBench以下の記録を消して割り当て直させる
        var descriptor = Object.FindObjectOfType<VRC.SDKBase.VRC_SceneDescriptor>();
        if (descriptor != null)
        {
            descriptor.NetworkIDCollection.RemoveAll(pair => pair.gameObject == null || pair.gameObject.transform.IsChildOf(benchGo.transform));
            EditorUtility.SetDirty(descriptor);
        }

        // ログパネル
        var logCanvas = CreateCanvas("LogPanel", benchGo.transform, new Vector2(1200, 800), 0.002f, new Vector3(0, 2.2f, 1.5f), 0, false);
        var logText = CreateText("LogText", logCanvas.transform, 20, "");
        var lrt = (RectTransform)logText.transform;
        lrt.anchorMin = Vector2.zero; lrt.anchorMax = Vector2.one; lrt.offsetMin = new Vector2(20, 20); lrt.offsetMax = new Vector2(-20, -20);

        // 設定パネル (スライダー、トグル、入力欄)
        var controlCanvas = CreateCanvas("ControlPanel", benchGo.transform, new Vector2(600, 570), 0.002f, new Vector3(2.3f, 1.5f, 1.2f), 35, true);
        var iterationsLabel = CreateText("IterationsLabel", controlCanvas.transform, 22, "n 10");
        Place((RectTransform)iterationsLabel.transform, 10, 10, 210, 40);
        var iterationsSlider = CreateSlider("IterationsSlider", controlCanvas.transform, 1, 50, 10, benchUdon);
        Place((RectTransform)iterationsSlider.transform, 230, 20, 350, 20);
        var chainLabel = CreateText("ChainLabel", controlCanvas.transform, 22, "deflate chain 1");
        Place((RectTransform)chainLabel.transform, 10, 60, 210, 40);
        var chainSlider = CreateSlider("ChainSlider", controlCanvas.transform, 1, 32, 1, benchUdon);
        Place((RectTransform)chainSlider.transform, 230, 70, 350, 20);
        var hmacFastToggle = CreateToggle("HmacFastToggle", controlCanvas.transform, "HMAC fast", 10, 110);

        var inputGo = TMP_DefaultControls.CreateInputField(new TMP_DefaultControls.Resources());
        inputGo.name = "UrlInput";
        inputGo.transform.SetParent(controlCanvas.transform, false);
        Place((RectTransform)inputGo.transform, 0, 160, 600, 410);
        var urlInput = inputGo.GetComponent<TMP_InputField>();
        urlInput.lineType = TMP_InputField.LineType.MultiLineNewline;
        urlInput.characterLimit = 0;
        urlInput.textComponent.fontSize = 14;
        urlInput.textComponent.alignment = TextAlignmentOptions.TopLeft;
        var placeholder = (TextMeshProUGUI)urlInput.placeholder;
        placeholder.fontSize = 14;
        placeholder.alignment = TextAlignmentOptions.TopLeft;
        placeholder.text = "save URL (empty: save.json)";

        var so = new SerializedObject(bench);
        so.FindProperty("base64Url").objectReferenceValue = base64Url;
        so.FindProperty("deflater").objectReferenceValue = deflater;
        so.FindProperty("hmacSha256").objectReferenceValue = hmacSha256;
        so.FindProperty("hmacSha256Fast").objectReferenceValue = hmacSha256Fast;
        so.FindProperty("idBitmap").objectReferenceValue = idBitmap;
        so.FindProperty("hmacFastToggle").objectReferenceValue = hmacFastToggle;
        so.FindProperty("sipHash24").objectReferenceValue = sipHash24;
        so.FindProperty("jsonAsset").objectReferenceValue = AssetDatabase.LoadAssetAtPath<TextAsset>(Dir + "/save.json");
        so.FindProperty("urlInput").objectReferenceValue = urlInput;
        so.FindProperty("logText").objectReferenceValue = logText;
        so.FindProperty("iterationsSlider").objectReferenceValue = iterationsSlider;
        so.FindProperty("iterationsLabel").objectReferenceValue = iterationsLabel;
        so.FindProperty("chainSlider").objectReferenceValue = chainSlider;
        so.FindProperty("chainLabel").objectReferenceValue = chainLabel;
        so.ApplyModifiedPropertiesWithoutUndo();
        UdonSharpEditorUtility.CopyProxyToUdon(bench);

        // ボタン
        string[] labels = { "1\nbase64url\nHMAC", "2\ndeflate\nbase64url\nHMAC", "3\nbase64url\nSipHash", "4\ndeflate\nbase64url\nSipHash",
                            "5\nbitmap\nbase64url\nHMAC", "6\nbitmap\nbase64url\nSipHash", "7\nbitmap\nbase64url\nSipHash raw" };
        string[] tips = { "base64url + HMAC", "deflate + base64url + HMAC", "base64url + SipHash", "deflate + base64url + SipHash",
                          "bitmap + base64url + HMAC", "bitmap + base64url + SipHash", "bitmap + base64url + SipHash raw" };
        for (int i = 0; i < ButtonCount; i++)
        {
            float x = -1.5f + 0.5f * i;
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "Button" + (i + 1);
            cube.transform.SetParent(benchGo.transform, false);
            cube.transform.localPosition = new Vector3(x, 1.0f, 1.0f);
            cube.transform.localScale = Vector3.one * 0.2f;
            // Interact はトリガーでも受けられる。プレイヤーが当たらないようにする
            cube.GetComponent<BoxCollider>().isTrigger = true;
            var button = UdonSharpUndo.AddComponent<SignBenchButton>(cube);
            var bso = new SerializedObject(button);
            bso.FindProperty("bench").objectReferenceValue = bench;
            bso.FindProperty("pattern").intValue = i + 1;
            bso.ApplyModifiedPropertiesWithoutUndo();
            UdonSharpEditorUtility.CopyProxyToUdon(button);
            var uso = new SerializedObject(UdonSharpEditorUtility.GetBackingUdonBehaviour(button));
            uso.FindProperty("interactText").stringValue = tips[i];
            uso.ApplyModifiedPropertiesWithoutUndo();

            var labelGo = new GameObject("Label" + (i + 1));
            labelGo.transform.SetParent(benchGo.transform, false);
            var label = labelGo.AddComponent<TextMeshPro>();
            var labelRt = (RectTransform)labelGo.transform;
            labelRt.sizeDelta = new Vector2(0.48f, 0.3f);
            labelRt.localPosition = new Vector3(x, 1.3f, 1.0f);
            label.fontSize = 0.5f;
            label.alignment = TextAlignmentOptions.Bottom;
            label.color = Color.white;
            label.text = labels[i];
        }

        // ソース表示パネル
        var sourceCanvas = CreateCanvas("SourcePanel", benchGo.transform, new Vector2(1300, 1080), 0.0016f, new Vector3(-2.6f, 1.5f, 1.0f), -40, true);
        var viewer = UdonSharpUndo.AddComponent<SourceViewer>(sourceCanvas);
        var viewerUdon = UdonSharpEditorUtility.GetBackingUdonBehaviour(viewer);
        CreateUiButton(sourceCanvas.transform, "< file", 10, 10, 110, viewerUdon, "PreviousFile");
        CreateUiButton(sourceCanvas.transform, "file >", 130, 10, 110, viewerUdon, "NextFile");
        var titleText = CreateText("Title", sourceCanvas.transform, 24, "");
        Place((RectTransform)titleText.transform, 260, 14, 1020, 40);

        // 縦横にスクロールする表示領域。Content の大きさは本文の文字数に合わせて決まる
        var scrollGo = DefaultControls.CreateScrollView(new DefaultControls.Resources());
        scrollGo.name = "Scroll";
        scrollGo.transform.SetParent(sourceCanvas.transform, false);
        Place((RectTransform)scrollGo.transform, 10, 60, 1280, 1010);
        scrollGo.GetComponent<Image>().color = new Color(0, 0, 0, 0);
        var scrollRect = scrollGo.GetComponent<ScrollRect>();
        scrollRect.horizontal = true;
        scrollRect.vertical = true;
        scrollRect.movementType = ScrollRect.MovementType.Clamped;
        scrollRect.scrollSensitivity = 40;
        foreach (var bar in scrollGo.GetComponentsInChildren<Scrollbar>(true))
        {
            bar.GetComponent<Image>().color = new Color(0.25f, 0.25f, 0.25f);
            bar.handleRect.GetComponent<Image>().color = new Color(0.8f, 0.8f, 0.8f);
        }
        var contentGo = scrollRect.content.gameObject;
        var crt = scrollRect.content;
        crt.anchorMin = crt.anchorMax = crt.pivot = new Vector2(0, 1);
        crt.anchoredPosition = Vector2.zero;
        var bodyText = contentGo.AddComponent<TextMeshProUGUI>();
        contentGo.name = "Body";
        bodyText.fontSize = 18;
        bodyText.alignment = TextAlignmentOptions.TopLeft;
        bodyText.color = Color.white;
        bodyText.enableWordWrapping = false;
        bodyText.richText = false;
        bodyText.raycastTarget = false;
        bodyText.text = "";
        var fitter = contentGo.AddComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var vso = new SerializedObject(viewer);
        var sources = vso.FindProperty("sources");
        sources.arraySize = SourceNames.Length;
        for (int i = 0; i < SourceNames.Length; i++)
        {
            sources.GetArrayElementAtIndex(i).objectReferenceValue = AssetDatabase.LoadAssetAtPath<TextAsset>(Dir + "/Source/" + SourceNames[i] + ".cs.txt");
        }
        vso.FindProperty("titleText").objectReferenceValue = titleText;
        vso.FindProperty("bodyText").objectReferenceValue = bodyText;
        vso.FindProperty("scrollRect").objectReferenceValue = scrollRect;
        vso.ApplyModifiedPropertiesWithoutUndo();
        UdonSharpEditorUtility.CopyProxyToUdon(viewer);

        // Navigation が None でない Selectable は、クリックで選択されたあと WASD の入力で値が動く
        foreach (var selectable in benchGo.GetComponentsInChildren<Selectable>(true))
        {
            var navigation = selectable.navigation;
            navigation.mode = Navigation.Mode.None;
            selectable.navigation = navigation;
        }

        // 身長の低いアバターでも届く大きさにする
        benchGo.transform.localScale = Vector3.one * 0.5f;

        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log("SETUP saved " + EditorSceneManager.SaveScene(scene));
        EditorApplication.Exit(0);
    }

    // 以下はプレイモードでの確認用。出力先は %TEMP%/udonchk
    const string Flag = "SceneSetup.play";
    static readonly string OutDir = Path.Combine(Path.GetTempPath(), "udonchk");
    static List<string> lines = new List<string>();
    static double startTime;
    static int step = 0;
    static bool waiting;

    public static void Play()
    {
        EditorSceneManager.OpenScene(ScenePath);
        SessionState.SetBool(Flag, true);
        EditorApplication.EnterPlaymode();
    }

    [InitializeOnLoadMethod]
    static void Hook()
    {
        if (!SessionState.GetBool(Flag, false)) return;
        Application.logMessageReceived += (msg, stack, type) =>
        {
            lines.Add("2026.12.31 23:00:00 " + type + "      -  " + msg);
            if (msg.Contains("[SignBench] total pattern=")) waiting = false;
        };
        startTime = EditorApplication.timeSinceStartup;
        EditorApplication.update += Tick;
    }

    static string Text(string name)
    {
        return GameObject.Find(name).GetComponent<TextMeshProUGUI>().text;
    }

    static void Tick()
    {
        if (EditorApplication.timeSinceStartup - startTime > 300) { Finish(3); return; }
        if (!EditorApplication.isPlaying || Time.frameCount < 30 || waiting) return;

        if (step == ButtonCount)
        {
            // スライダー、トグル、入力欄を変えて、もう一度すべてのボタンを押す
            File.WriteAllLines(Path.Combine(OutDir, "log_udon_1.txt"), lines);
            lines.Clear();
            lines.Add("LABELS before: " + Text("IterationsLabel") + " / " + Text("ChainLabel"));
            GameObject.Find("IterationsSlider").GetComponent<Slider>().value = 3;
            GameObject.Find("ChainSlider").GetComponent<Slider>().value = 8;
            GameObject.Find("HmacFastToggle").GetComponent<Toggle>().isOn = true;
            lines.Add("LABELS after: " + Text("IterationsLabel") + " / " + Text("ChainLabel"));
            GameObject.Find("UrlInput").GetComponent<TMP_InputField>().text = File.ReadAllText(Path.Combine(OutDir, "custom.txt"));
        }
        if (step == ButtonCount * 2)
        {
            // 入力欄を空に戻し、探索の深さだけを変えた結果を見る
            File.WriteAllLines(Path.Combine(OutDir, "log_udon_2.txt"), lines);
            lines.Clear();
            GameObject.Find("UrlInput").GetComponent<TMP_InputField>().text = "";
        }
        if (step >= ButtonCount * 3)
        {
            lines.Add("PANEL>>>\n" + Text("LogText") + "<<<PANEL");
            var viewer = GameObject.Find("SourcePanel").GetComponent<UdonBehaviour>();
            var scroll = GameObject.Find("Scroll").GetComponent<ScrollRect>();
            for (int i = 0; i < SourceNames.Length + 1; i++)
            {
                Canvas.ForceUpdateCanvases();
                var body = GameObject.Find("Body").GetComponent<TextMeshProUGUI>();
                lines.Add("VIEWER " + Text("Title") + " | lines=" + body.text.Split('\n').Length
                    + " content=" + scroll.content.rect.size + " viewport=" + scroll.viewport.rect.size
                    + " verts=" + body.textInfo.meshInfo[0].vertexCount + " pos=" + scroll.normalizedPosition);
                scroll.normalizedPosition = new Vector2(1, 0);
                if (i == 0) GameObject.Find("NextFile").GetComponent<Button>().onClick.Invoke();
                else if (i == SourceNames.Length - 1) viewer.SendCustomEvent("PreviousFile");
                else viewer.SendCustomEvent("NextFile");
            }
            Finish(0);
            return;
        }
        waiting = true;
        GameObject.Find("Button" + (step % ButtonCount + 1)).GetComponent<UdonBehaviour>().SendCustomEvent("_interact");
        step++;
    }

    static void Finish(int code)
    {
        File.WriteAllLines(Path.Combine(OutDir, "log_udon_3.txt"), lines);
        SessionState.SetBool(Flag, false);
        EditorApplication.Exit(code);
    }
}
