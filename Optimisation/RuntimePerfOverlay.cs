#nullable enable
using System;
using Unity.Profiling;
using UnityEngine;

public sealed class RuntimePerfOverlay : MonoBehaviour
{
    private static RuntimePerfOverlay? _instance;

    private ProfilerRecorder _recMain, _recRender, _recDrawCalls, _recSetPass, _recShadows, _recTris, _recGcBytes, _recRam;
    private readonly FrameTiming[] _timings = new FrameTiming[1];
    private readonly float[] _ringTotal = new float[60];
    private readonly float[] _sortBuf = new float[60];
    private int _ringIdx, _ringCount;

    private float _budgetMs = 16.67f;
    private float _nextUiRefresh;

    // Cached display state (updated at 4 Hz)
    private string _verdictTitle = "Measuring...";
    private string _verdictDetail = "";
    private Color _verdictColor = new(0.31f, 0.66f, 0.87f);
    private string _countersLine1 = "";
    private string _countersLine2 = "";

    private readonly float[] _barRatios = new float[5];
    private readonly string[] _barValues = { "0.00 ms", "0.00 ms", "0.00 ms", "0.00 ms", "N/A" };
    private static readonly string[] BarLabels = { "Total", "CPU Actif", "GPU Wait", "RenderThr", "GPU" };
    private static readonly Color[] BarColors =
    {
        new(0.90f, 0.91f, 0.93f),
        new(0.31f, 0.66f, 0.87f),
        new(0.68f, 0.71f, 0.74f),
        new(0.96f, 0.64f, 0.38f),
        new(0.91f, 0.44f, 0.32f)
    };

    private GUIStyle? _titleStyle, _labelStyle, _valueStyle, _smallStyle;

    public static bool Toggle(int targetFps = 0)
    {
        if (_instance != null)
        {
            if (targetFps > 0)
            {
                _instance._budgetMs = 1000f / Mathf.Clamp(targetFps, 15, 360);
                return true;
            }
            Destroy(_instance.gameObject);
            _instance = null;
            return false;
        }

        var go = new GameObject("[RuntimePerfOverlay]");
        DontDestroyOnLoad(go);
        _instance = go.AddComponent<RuntimePerfOverlay>();
        if (targetFps > 0) _instance._budgetMs = 1000f / Mathf.Clamp(targetFps, 15, 360);
        return true;
    }

    private void OnEnable()
    {
        _recMain = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Main Thread Frame Time", 8);
        if (!_recMain.Valid) _recMain = ProfilerRecorder.StartNew(ProfilerCategory.Internal, "Main Thread", 8);
        _recRender    = ProfilerRecorder.StartNew(ProfilerCategory.Render, "CPU Render Thread Frame Time", 8);
        _recDrawCalls = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Draw Calls Count");
        _recSetPass   = ProfilerRecorder.StartNew(ProfilerCategory.Render, "SetPass Calls Count");
        _recShadows   = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Shadow Casters Count");
        _recTris      = ProfilerRecorder.StartNew(ProfilerCategory.Render, "Triangles Count");
        _recGcBytes   = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "GC Allocated In Frame");
        _recRam       = ProfilerRecorder.StartNew(ProfilerCategory.Memory, "Total Used Memory");
    }

    private void OnDisable()
    {
        Dispose(ref _recMain);
        Dispose(ref _recRender);
        Dispose(ref _recDrawCalls);
        Dispose(ref _recSetPass);
        Dispose(ref _recShadows);
        Dispose(ref _recTris);
        Dispose(ref _recGcBytes);
        Dispose(ref _recRam);
    }

    private void OnDestroy()
    {
        if (_instance == this) _instance = null;
    }

    private void Update()
    {
        FrameTimingManager.CaptureFrameTimings();
        float ftTotal = 0f, ftMain = 0f, ftWait = 0f, ftRender = 0f, ftGpu = 0f;
        if (FrameTimingManager.GetLatestTimings(1, _timings) > 0)
        {
            var t = _timings[0];
            ftTotal  = (float)t.cpuFrameTime;
            ftMain   = (float)t.cpuMainThreadFrameTime;
            ftWait   = (float)t.cpuMainThreadPresentWaitTime;
            ftRender = (float)t.cpuRenderThreadFrameTime;
            ftGpu    = (float)t.gpuFrameTime;
        }

        float fallbackMs = Time.unscaledDeltaTime * 1000f;
        float mainTotal  = ftMain > 0.01f ? ftMain : (RecMs(_recMain) is > 0.01f and var rm ? rm : fallbackMs);
        float totalMs    = ftTotal > 0.01f ? ftTotal : mainTotal;
        float mainActif  = Mathf.Max(0f, mainTotal - ftWait);
        float renderMs   = ftRender > 0.01f ? ftRender : RecMs(_recRender);

        // Ring buffer every frame (0 alloc) for accurate avg/p95
        _ringTotal[_ringIdx] = totalMs;
        _ringIdx = (_ringIdx + 1) % _ringTotal.Length;
        if (_ringCount < _ringTotal.Length) _ringCount++;

        if (Time.unscaledTime < _nextUiRefresh) return;
        _nextUiRefresh = Time.unscaledTime + 0.25f;

        float scale = Mathf.Max(_budgetMs * 1.5f, totalMs, ftGpu, 16.67f);
        _barRatios[0] = Mathf.Clamp01(totalMs / scale);
        _barRatios[1] = Mathf.Clamp01(mainActif / scale);
        _barRatios[2] = Mathf.Clamp01(ftWait / scale);
        _barRatios[3] = Mathf.Clamp01(renderMs / scale);
        _barRatios[4] = Mathf.Clamp01(ftGpu / scale);

        _barValues[0] = $"{totalMs:F2} ms ({(totalMs > 0.01f ? 1000f / totalMs : 0f):F0})";
        _barValues[1] = $"{mainActif:F2} ms";
        _barValues[2] = $"{ftWait:F2} ms";
        _barValues[3] = $"{renderMs:F2} ms";
        _barValues[4] = ftGpu > 0.001f ? $"{ftGpu:F2} ms" : "N/A";

        ComputeStats(out float avgMs, out float p95Ms);
        EvaluateVerdict(totalMs, mainActif, ftWait, renderMs, ftGpu, avgMs, p95Ms);

        _countersLine1 = _recDrawCalls.Valid
            ? $"DC: {RecVal(_recDrawCalls)}  |  SetPass: {RecVal(_recSetPass)}  |  Shadows: {RecVal(_recShadows)}  |  Tris: {RecVal(_recTris) / 1000f:F1}K"
            : "Render counters: Development Build required";

        _countersLine2 = $"Avg: {avgMs:F2}ms  |  P95: {p95Ms:F2}ms  |  GC/f: {RecVal(_recGcBytes) / 1024f:F1} KB  |  RAM: {RecVal(_recRam) / (1024f * 1024f):F0} MB";
    }

    private void EvaluateVerdict(float total, float mainActif, float wait, float render, float gpu, float avg, float p95)
    {
        if (gpu >= _budgetMs * 0.95f && gpu >= mainActif)
        {
            _verdictTitle  = $"GPU-BOUND ({gpu:F2} / {_budgetMs:F1} ms)";
            _verdictDetail = "Check ShadowCasters, RenderScale, Shaders, PostProcess";
            _verdictColor  = new Color(0.91f, 0.44f, 0.32f);
        }
        else if (wait > _budgetMs * 0.25f && mainActif < _budgetMs * 0.85f && total >= _budgetMs * 0.95f)
        {
            _verdictTitle  = $"GPU WAIT / VSYNC (Wait {wait:F2} ms)";
            _verdictDetail = $"CPU Actif: {mainActif:F2} ms — disable VSync to confirm GPU bottleneck";
            _verdictColor  = new Color(0.96f, 0.64f, 0.38f);
        }
        else if (render >= _budgetMs * 0.9f && render > mainActif)
        {
            _verdictTitle  = $"RENDER THREAD-BOUND ({render:F2} ms)";
            _verdictDetail = "Too many DrawCalls / SetPass / ShadowCasters";
            _verdictColor  = new Color(0.96f, 0.64f, 0.38f);
        }
        else if (mainActif >= _budgetMs * 0.95f)
        {
            _verdictTitle  = $"CPU MAIN-BOUND ({mainActif:F2} ms)";
            _verdictDetail = "Scripts / Physics / Culling / GC saturating Main Thread";
            _verdictColor  = new Color(0.94f, 0.14f, 0.24f);
        }
        else
        {
            _verdictTitle  = $"OK — {total:F2} ms ({(total > 0.01f ? 1000f / total : 0f):F0} FPS)";
            _verdictDetail = $"Budget: {_budgetMs:F1} ms | 60f avg {avg:F2} ms (P95 {p95:F2} ms)";
            _verdictColor  = new Color(0.16f, 0.62f, 0.56f);
        }
    }

    private void OnGUI()
    {
        EnsureStyles();

        const float w = 390f, h = 196f, pad = 10f;
        var panel = new Rect(12f, 12f, w, h);

        DrawRect(panel, new Color(0.08f, 0.09f, 0.11f, 0.88f));
        DrawRect(new Rect(panel.x, panel.y, 4f, 40f), _verdictColor);

        float y = panel.y + 6f;
        GUI.Label(new Rect(panel.x + pad, y, w - pad * 2, 18f), _verdictTitle, _titleStyle);
        y += 17f;
        GUI.Label(new Rect(panel.x + pad, y, w - pad * 2, 16f), _verdictDetail, _smallStyle);
        y += 22f;

        const float labelW = 68f, valW = 92f, barH = 11f;
        float trackW = w - pad * 2 - labelW - valW - 10f;

        for (int i = 0; i < 5; i++)
        {
            GUI.Label(new Rect(panel.x + pad, y - 2f, labelW, 16f), BarLabels[i], _labelStyle);
            var track = new Rect(panel.x + pad + labelW, y + 1f, trackW, barH);
            DrawRect(track, new Color(0.04f, 0.05f, 0.06f, 0.9f));
            DrawRect(new Rect(track.x, track.y, track.width * _barRatios[i], barH), BarColors[i]);
            GUI.Label(new Rect(track.xMax + 6f, y - 2f, valW, 16f), _barValues[i], _valueStyle);
            y += 18f;
        }

        y += 6f;
        DrawRect(new Rect(panel.x + pad, y, w - pad * 2, 1f), new Color(1f, 1f, 1f, 0.12f));
        y += 5f;
        GUI.Label(new Rect(panel.x + pad, y, w - pad * 2, 16f), _countersLine1, _smallStyle);
        y += 16f;
        GUI.Label(new Rect(panel.x + pad, y, w - pad * 2, 16f), _countersLine2, _smallStyle);

        GUI.color = Color.white;
    }

    private void EnsureStyles()
    {
        if (_titleStyle != null) return;
        _titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold, normal = { textColor = Color.white } };
        _labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 11, normal = { textColor = new Color(0.84f, 0.86f, 0.90f) } };
        _valueStyle = new GUIStyle(GUI.skin.label) { fontSize = 11, alignment = TextAnchor.MiddleRight, normal = { textColor = Color.white } };
        _smallStyle = new GUIStyle(GUI.skin.label) { fontSize = 10, normal = { textColor = new Color(0.72f, 0.76f, 0.82f) } };
    }

    private void ComputeStats(out float avg, out float p95)
    {
        if (_ringCount == 0) { avg = p95 = 0f; return; }
        float sum = 0f;
        for (int i = 0; i < _ringCount; i++) sum += _ringTotal[i];
        avg = sum / _ringCount;

        Array.Copy(_ringTotal, _sortBuf, _ringCount);
        Array.Sort(_sortBuf, 0, _ringCount);
        p95 = _sortBuf[Mathf.Min((int)((_ringCount - 1) * 0.95f), _ringCount - 1)];
    }

    private static void DrawRect(Rect r, Color c)
    {
        GUI.color = c;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
    }

    private static float RecMs(ProfilerRecorder r)
        => r.Valid && r.Count > 0 ? (r.UnitType == ProfilerMarkerDataUnit.TimeNanoseconds ? r.LastValue * 1e-6f : r.LastValue) : 0f;

    private static long RecVal(ProfilerRecorder r) => r.Valid ? r.LastValue : 0;

    private static void Dispose(ref ProfilerRecorder r) { if (r.Valid) r.Dispose(); }
}