using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;

public class DJPipelineEvaluator : MonoBehaviour
{
    public static DJPipelineEvaluator Instance { get; private set; }

    [Header("Referencias")]
    public DJ_Manager djManager;
    public DJPipelineChart activeChart;
    [Tooltip("Puente UDP de esta PC (A) hacia la PC B. Se usa para avisarle cuando arranca/termina la ventana del pipeline y cada vez que el jugador A acierta una interaccion (para que B sepa cuando hacer un gesto).")]
    public CrossPC_OculusBridge bridge;

    [System.Serializable]
    public struct MapeoControlObjeto
    {
        public DJControlTarget control;
        [Tooltip("Arrastra aca el VR_Boton, VR_Fader o VR_Knob_Joystick correspondiente a este control.")]
        public MonoBehaviour objetoControl;
    }

    [Header("Resaltado de controles fisicos (Jugador A)")]
    [Tooltip("Por cada control del chart, el objeto fisico (boton/fader/knob) que hay que iluminar cuando se acerca su turno.")]
    public List<MapeoControlObjeto> mapeoControlAObjeto = new List<MapeoControlObjeto>();
    [Tooltip("Cuantos segundos antes de targetTime se enciende el resaltado del control.")]
    public float anticipacionResaltado = 1.5f;

    [Header("UI de Cuenta Regresiva (Opcional)")]
    public TextMeshProUGUI countdownText;

    private TextMeshProUGUI scoreComboText;
    private TextMeshProUGUI teamScoreInVR;

    [Header("Puntuación")]
    public int currentScore = 0;
    public int currentCombo = 0;

    public event Action OnPipelineStarted;
    public event Action<PipelineNode, int> OnNodeHitEvent;
    public event Action<PipelineNode> OnNodeMissedEvent;

    public float CurrentSongTime => songTimer;
    public bool IsRunning => isRunning;

    private float songTimer = 0f;
    private FMOD.Studio.EventInstance referenceTrack;
    private bool isRunning = false;
    private bool isCountingDown = false;
    private bool chartFinished;
    private bool referenceStarted;

    private void Awake()
    {
        Instance = this;
        ConstruirUIBasica();
        ActualizarScoreComboUI();
    }

    private void ConstruirUIBasica()
    {
        var canvasGO = new GameObject("Pipeline_HUD_Canvas");
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);

        if (countdownText == null)
        {
            var countdownGO = new GameObject("CountdownText", typeof(RectTransform));
            countdownGO.transform.SetParent(canvasGO.transform, false);
            var rt = countdownGO.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(600, 300);

            var tmp = countdownGO.AddComponent<TextMeshProUGUI>();
            tmp.font = TMP_Settings.defaultFontAsset;
            tmp.fontSize = 180;
            tmp.fontStyle = FontStyles.Bold;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.color = new Color(1f, 0.85f, 0.2f);
            tmp.text = "";
            countdownGO.SetActive(false);

            countdownText = tmp;
        }

        var scoreGO = new GameObject("ScoreComboText", typeof(RectTransform));
        scoreGO.transform.SetParent(canvasGO.transform, false);
        var scoreRT = scoreGO.GetComponent<RectTransform>();
        scoreRT.anchorMin = new Vector2(0f, 1f);
        scoreRT.anchorMax = new Vector2(0f, 1f);
        scoreRT.pivot = new Vector2(0f, 1f);
        scoreRT.anchoredPosition = new Vector2(30f, -30f);
        scoreRT.sizeDelta = new Vector2(650f, 220f);

        scoreComboText = scoreGO.AddComponent<TextMeshProUGUI>();
        scoreComboText.font = TMP_Settings.defaultFontAsset;
        scoreComboText.fontSize = 36;
        scoreComboText.fontStyle = FontStyles.Bold;
        scoreComboText.alignment = TextAlignmentOptions.TopLeft;
        scoreComboText.color = Color.white;

        FuserBeatbarUI beatbar = djManager != null ? djManager.fuserBeatbarUI : null;
        if (beatbar == null || !beatbar.TryGetComponent(out Canvas beatbarCanvas) ||
            beatbarCanvas.renderMode != RenderMode.WorldSpace)
            return;

        var resultGO = new GameObject("TeamScoreVR", typeof(RectTransform));
        resultGO.layer = beatbar.gameObject.layer;
        resultGO.transform.SetParent(beatbar.transform, false);
        var resultRT = resultGO.GetComponent<RectTransform>();
        resultRT.anchorMin = resultRT.anchorMax = resultRT.pivot = new Vector2(0.5f, 1f);
        resultRT.anchoredPosition = new Vector2(0f, -12f);
        resultRT.sizeDelta = new Vector2(870f, 154f);

        teamScoreInVR = resultGO.AddComponent<TextMeshProUGUI>();
        teamScoreInVR.font = scoreComboText.font;
        teamScoreInVR.fontStyle = FontStyles.Bold;
        teamScoreInVR.alignment = TextAlignmentOptions.Top;
        teamScoreInVR.color = Color.white;
        teamScoreInVR.enableAutoSizing = true;
        teamScoreInVR.fontSizeMin = 22f;
        teamScoreInVR.fontSizeMax = 42f;
        teamScoreInVR.raycastTarget = false;
        resultGO.SetActive(false);
    }

    internal void ActualizarScoreComboUI()
    {
        if (scoreComboText == null) return;

        if (teamScoreInVR != null) teamScoreInVR.gameObject.SetActive(chartFinished);

        if (!chartFinished)
        {
            scoreComboText.text = $"Puntos DJ: {currentScore}\nCombo: {currentCombo}";
            return;
        }

        string summary;
        if (bridge != null && bridge.IsWaitingForPipelineResults)
        {
            summary = $"Puntos DJ: {currentScore}\nEsperando las poses del jugador B...";
        }
        else
        {
            int posesDone = bridge != null ? bridge.PosesDone : 0;
            int posesAssigned = bridge != null ? bridge.PosesAssigned : 0;
            summary = DJPipelineRules.TeamScore(currentScore, posesDone, posesAssigned);
            if (bridge != null && bridge.PipelineResultsIncomplete)
                summary += "\nResultados de poses incompletos";
        }

        scoreComboText.text = summary;
        if (teamScoreInVR != null) teamScoreInVR.text = summary;
    }

    [ContextMenu("TEST: Iniciar Pipeline (StartCountdown)")]
    public void StartCountdown()
    {
        if (isRunning || isCountingDown || (bridge != null && bridge.IsWaitingForPipelineResults)) return;
        StartCoroutine(CountdownRoutine());
    }

    private IEnumerator CountdownRoutine()
    {
        isCountingDown = true;

        if (countdownText != null) countdownText.gameObject.SetActive(true);

        if (countdownText != null) countdownText.text = "3";
        Debug.Log("<color=yellow>[PIPELINE] 3...</color>");
        yield return new WaitForSeconds(1.0f);

        if (countdownText != null) countdownText.text = "2";
        Debug.Log("<color=yellow>[PIPELINE] 2...</color>");
        yield return new WaitForSeconds(1.0f);

        if (countdownText != null) countdownText.text = "1";
        Debug.Log("<color=yellow>[PIPELINE] 1...</color>");
        yield return new WaitForSeconds(1.0f);

        isCountingDown = false;
        StartPipeline();
        if (countdownText != null)
            countdownText.text = isRunning ? "GO!" : "Pista no disponible";

        yield return new WaitForSeconds(0.5f);
        if (countdownText != null) countdownText.gameObject.SetActive(false);
    }

    private IResaltable BuscarResaltable(DJControlTarget control)
    {
        foreach (var mapeo in mapeoControlAObjeto)
        {
            if (mapeo.control == control) return mapeo.objetoControl as IResaltable;
        }
        return null;
    }

    public void StartPipeline()
    {
        if (isRunning || isCountingDown || (bridge != null && bridge.IsWaitingForPipelineResults))
            return;

        if (activeChart == null || djManager == null ||
            !djManager.TryStartPipelineReference(activeChart.referenceChannel, out referenceTrack))
        {
            Debug.LogWarning("[PIPELINE] No hay una pista FMOD de referencia disponible para el chart.");
            return;
        }

        songTimer = 0f;
        referenceStarted = false;
        currentScore = 0;
        currentCombo = 0;
        isRunning = true;
        chartFinished = false;

        foreach (var node in activeChart.nodes)
        {
            node.isSpawned = false;
            node.isEvaluated = false;
            node.resaltadoActivado = false;
            BuscarResaltable(node.targetControl)?.SetResaltado(false);
        }

        if (bridge != null) bridge.StartPipelineSession();
        ActualizarScoreComboUI();
        OnPipelineStarted?.Invoke();
    }

    public void AbortarPipeline()
    {
        if (bridge != null) bridge.CancelPipelineSession();
        if (isRunning)
        {
            isRunning = false;
            djManager.EndPipelineReference();

            foreach (var node in activeChart.nodes)
            {
                node.resaltadoActivado = false;
                BuscarResaltable(node.targetControl)?.SetResaltado(false);
            }

            Debug.LogWarning("[PIPELINE] Se interrumpio la conexion con el jugador B.");
        }

        ActualizarScoreComboUI();
    }

    private void Update()
    {
        if (Keyboard.current != null && Keyboard.current.pKey.wasPressedThisFrame)
            StartCountdown();

        if (!isRunning) return;

        if (!djManager.IsPipelineReference(referenceTrack) ||
            referenceTrack.getPlaybackState(out var playbackState) != FMOD.RESULT.OK ||
            playbackState == FMOD.Studio.PLAYBACK_STATE.STOPPED ||
            playbackState == FMOD.Studio.PLAYBACK_STATE.STOPPING)
        {
            foreach (var node in activeChart.nodes)
            {
                if (node.isEvaluated) continue;
                node.isEvaluated = true;
                OnNodeMissed(node);
            }

            CheckChartFinished();
            return;
        }

        if (playbackState == FMOD.Studio.PLAYBACK_STATE.STARTING) return;
        referenceStarted = true;
        if (!TryReadSongTime(out float currentTime)) return;

        if (currentTime < songTimer)
        {
            foreach (var node in activeChart.nodes)
            {
                if (!node.resaltadoActivado || node.isEvaluated) continue;
                node.resaltadoActivado = false;
                BuscarResaltable(node.targetControl)?.SetResaltado(false);
            }
        }

        songTimer = currentTime;
        if (Keyboard.current != null && Keyboard.current.hKey.wasPressedThisFrame)
            ForzarHitDeProximoNodo();

        foreach (var node in activeChart.nodes)
        {
            if (node.isEvaluated) continue;

            if (songTimer > node.targetTime + node.timeWindow)
            {
                node.isEvaluated = true;
                OnNodeMissed(node);
            }
            else if (songTimer >= node.targetTime - anticipacionResaltado)
            {
                node.resaltadoActivado = true;
                ActualizarColorPorValorActual(node);
            }
        }

        CheckChartFinished();
    }

    private bool TryReadSongTime(out float currentTime)
    {
        currentTime = songTimer;
        if (referenceTrack.getPaused(out bool paused) != FMOD.RESULT.OK || paused ||
            referenceTrack.getTimelinePosition(out int positionMs) != FMOD.RESULT.OK)
            return false;

        currentTime = positionMs / 1000f;
        return true;
    }

    private void CheckChartFinished()
    {
        foreach (var node in activeChart.nodes)
        {
            if (!node.isEvaluated) return;
        }

        isRunning = false;
        chartFinished = true;
        djManager.EndPipelineReference();
        if (bridge != null) bridge.FinishPipelineSession(currentScore);
        ActualizarScoreComboUI();
        Debug.Log($"[PIPELINE] Chart terminado. Puntos DJ: {currentScore}");
    }

    public void SubmitInput(DJControlTarget control, float rawNormalizedValue)
    {
        if (!isRunning || !referenceStarted || control == DJControlTarget.None ||
            !TryReadSongTime(out float inputTime))
            return;

        int playerLevel = DJPipelineRules.ControlLevel(rawNormalizedValue);
        bool discrete = DJPipelineRules.IsDiscrete(control);

        for (int i = 0; i < activeChart.nodes.Count; i++)
        {
            PipelineNode node = activeChart.nodes[i];

            if (node.isEvaluated) continue;

            if (node.targetControl == control)
            {
                if (!discrete && inputTime >= node.targetTime - anticipacionResaltado && inputTime <= node.targetTime + node.timeWindow)
                {
                    BuscarResaltable(control)?.SetProximidadColor(DJPipelineRules.ControlProximity(playerLevel, node.targetLevel));
                }

                bool timeValid = inputTime >= node.targetTime - 0.15f && inputTime <= node.targetTime + node.timeWindow;
                bool levelValid = discrete || (Mathf.Abs(playerLevel - node.targetLevel) <= node.levelTolerance);

                if (timeValid && levelValid)
                {
                    node.isEvaluated = true;
                    OnNodeHit(node, playerLevel);
                    break;
                }
            }
        }
    }

    private void ForzarHitDeProximoNodo()
    {
        if (activeChart == null) return;
        for (int i = 0; i < activeChart.nodes.Count; i++)
        {
            PipelineNode node = activeChart.nodes[i];
            if (!node.isEvaluated)
            {
                node.isEvaluated = true;
                OnNodeHit(node, node.targetLevel);
                return;
            }
        }
    }

    private void ActualizarColorPorValorActual(PipelineNode node)
    {
        MonoBehaviour ctrlObj = null;
        foreach (var mapeo in mapeoControlAObjeto)
        {
            if (mapeo.control == node.targetControl)
            {
                ctrlObj = mapeo.objetoControl;
                break;
            }
        }
        if (ctrlObj == null) return;

        float normVal = -1f;
        if (ctrlObj is VR_Knob_Joystick knob) normVal = knob.CurrentNormalizedValue;
        else if (ctrlObj is VR_Fader fader) normVal = fader.currentValue;

        if (normVal >= 0f && ctrlObj is IResaltable resaltable)
        {
            int currentLevel = DJPipelineRules.ControlLevel(normVal);
            resaltable.SetProximidadColor(DJPipelineRules.ControlProximity(currentLevel, node.targetLevel));
        }
        else if (ctrlObj is IResaltable btnResaltable)
        {
            btnResaltable.SetResaltado(true);
        }
    }

    private void OnNodeHit(PipelineNode node, int levelReached)
    {
        currentCombo++;
        currentScore += 100 * currentCombo;
        Debug.Log($"<color=green>[HIT!]</color> Control: {node.targetControl} | Nivel Objetivo: {node.targetLevel} | Alcanzado: {levelReached} | Combo: {currentCombo}");
        if (bridge != null) bridge.SendPipelineHit(node.targetControl);

        foreach (var mapeo in mapeoControlAObjeto)
        {
            if (mapeo.control == node.targetControl && mapeo.objetoControl != null)
            {
                mapeo.objetoControl.SendMessage("FlashSuccess", SendMessageOptions.DontRequireReceiver);
                break;
            }
        }

        ActualizarScoreComboUI();
        OnNodeHitEvent?.Invoke(node, levelReached);
    }

    private void OnNodeMissed(PipelineNode node)
    {
        currentCombo = 0;
        Debug.Log($"<color=red>[MISS!]</color> Tiempo agotado para {node.targetControl} (Nivel pedido: {node.targetLevel})");
        BuscarResaltable(node.targetControl)?.SetResaltado(false);
        ActualizarScoreComboUI();
        OnNodeMissedEvent?.Invoke(node);
    }
}