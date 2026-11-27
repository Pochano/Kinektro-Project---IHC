using UnityEngine;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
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
    internal event Action OnPracticeFinished;
    public event Action<PipelineNode, int> OnNodeHitEvent;
    public event Action<PipelineNode> OnNodeMissedEvent;

    public float CurrentSongTime => songTimer;
    public bool IsRunning => isRunning;
    internal bool InPractice { get; private set; }
    internal bool IsCountingDown => isCountingDown;
    internal bool CoopCountdownPending => isCountingDown && KinektroSession.Role == KinektroRole.GameVr;
    internal bool HeadsetSuspended { get; private set; }
    internal int CountdownNumber { get; private set; }
    internal int GuidedStepCount => activeChart == null ? 0 : Mathf.Min(2, activeChart.nodes.Count);
    internal bool GuidedPhaseComplete => guidedPracticeHits == GuidedStepCount;

    internal bool PracticeControlsLocked => InPractice && (!isRunning || waitingForPracticeConfirmation);

    private const float PracticeTimeLimit = 40f;
    private const float PracticeTargetHold = 0.15f;
    private readonly Dictionary<PipelineNode, float> practiceHoldStart = new Dictionary<PipelineNode, float>();
    private float practiceTimeRemaining;
    private PipelineNode guidedNote;
    private bool practiceArmed;
    private bool waitingForPracticeConfirmation;
    private int guidedPracticeHits;
    private bool CanStartCoopRound => KinektroSession.Role != KinektroRole.GameVr ||
        (bridge != null && bridge.PeerReady);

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

        if (countdownText.transform.parent == canvasGO.transform)
        {
            var countdownRect = countdownText.rectTransform;
            countdownText.gameObject.layer = beatbar.gameObject.layer;
            countdownRect.SetParent(beatbar.transform, false);
            countdownRect.sizeDelta = new Vector2(860f, 310f);
            countdownText.enableAutoSizing = true;
            countdownText.fontSizeMin = 38f;
            countdownText.fontSizeMax = 180f;
            countdownText.raycastTarget = false;
        }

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

        if (InPractice)
        {
            if (teamScoreInVR != null) teamScoreInVR.gameObject.SetActive(false);
            scoreComboText.gameObject.SetActive(false);
            return;
        }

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

    internal void ConfigurePractice(DJPipelineChart chart)
    {
        activeChart = chart;
        InPractice = true;
        ActualizarScoreComboUI();
    }

    internal void SetHeadsetSuspended(bool suspended)
    {
        if (HeadsetSuspended == suspended) return;
        HeadsetSuspended = suspended;
        if (suspended) practiceHoldStart.Clear();
        if (djManager != null) djManager.SetHeadsetPaused(suspended);
    }

    internal void StartPracticeFromController()
    {
        if (!InPractice) return;
        practiceArmed = true;
        StartCountdown();
    }

    internal void PausePracticeForConfirmation(bool paused)
    {
        if (!InPractice || !isRunning || waitingForPracticeConfirmation == paused) return;

        waitingForPracticeConfirmation = paused;
        if (guidedNote == null && !HeadsetSuspended && referenceTrack.isValid())
            referenceTrack.setPaused(paused);
    }

    internal bool CanShowNote(PipelineNode node)
    {
        if (!InPractice) return true;
        if (waitingForPracticeConfirmation) return false;
        return GuidedPhaseComplete || activeChart.nodes[guidedPracticeHits] == node;
    }

    internal void StartCooperativeCountdown()
    {
        if (KinektroSession.Role == KinektroRole.GameVr && !isRunning && !isCountingDown)
            StartCoroutine(CountdownRoutine(cooperative: true));
    }

    public void StartCountdown()
    {
        if (isRunning || isCountingDown || HeadsetSuspended || !CanStartCoopRound ||
            (InPractice && (!practiceArmed || (chartFinished && GuidedPhaseComplete))) ||
            (!InPractice && bridge != null && bridge.IsWaitingForPipelineResults)) return;

        practiceTimeRemaining = PracticeTimeLimit;
        StartCoroutine(CountdownRoutine(cooperative: KinektroSession.Role == KinektroRole.GameVr));
    }

    private IEnumerator CountdownRoutine(bool cooperative)
    {
        isCountingDown = true;
        if (!InPractice && countdownText != null) countdownText.gameObject.SetActive(true);

        float remaining = 3f;
        bool resetConsole = cooperative;
        while (remaining > 0f)
        {
            if (cooperative && !CanStartCoopRound)
            {
                CountdownNumber = 0;
                const string message = "Esperando la calibración del jugador 2…";
                if (countdownText != null && countdownText.text != message)
                    countdownText.SetText(message);
                remaining = 3f;
                resetConsole = true;
                yield return null;
                continue;
            }

            if (HeadsetSuspended)
            {
                yield return null;
                continue;
            }

            if (resetConsole)
            {
                PrepareCoopConsole();
                resetConsole = false;
            }

            int count = Mathf.CeilToInt(remaining);
            if (CountdownNumber != count)
            {
                CountdownNumber = count;
                countdownText?.SetText(count.ToString());
            }
            yield return null;
            if (!HeadsetSuspended && (!cooperative || CanStartCoopRound))
                remaining -= Time.unscaledDeltaTime;
        }

        CountdownNumber = 0;
        isCountingDown = false;
        StartPipeline();
        if (countdownText == null || InPractice) yield break;

        countdownText.SetText(isRunning ? "GO!" : "Pista no disponible");
        yield return new WaitForSecondsRealtime(0.5f);
        if (!isCountingDown) countdownText.gameObject.SetActive(false);
    }

    private IResaltable BuscarResaltable(DJControlTarget control) => FindMappedControl(control) as IResaltable;

    internal MonoBehaviour FindMappedControl(DJControlTarget control)
    {
        foreach (var mapeo in mapeoControlAObjeto)
        {
            if (mapeo.control == control) return mapeo.objetoControl;
        }
        return null;
    }

    public void StartPipeline()
    {
        if (isRunning || isCountingDown || HeadsetSuspended || !CanStartCoopRound ||
            (InPractice && (!practiceArmed || (chartFinished && GuidedPhaseComplete))) ||
            (!InPractice && bridge != null && bridge.IsWaitingForPipelineResults))
            return;

        if (InPractice && djManager != null) PreparePracticeDecks();
        else if (KinektroSession.Role == KinektroRole.GameVr) PrepareCoopConsole();

        if (activeChart == null || djManager == null ||
            !djManager.TryStartPipelineReference(activeChart.referenceChannel, out referenceTrack,
                activeChart.referenceEvent, fixedClock: InPractice || activeChart.lockReferenceTransport,
                allowTempoChanges: !InPractice && activeChart.allowReferenceTempo))
        {
            Debug.LogWarning("[PIPELINE] No hay una pista FMOD de referencia disponible para el chart.");
            return;
        }

        if (InPractice && practiceTimeRemaining <= 0f) practiceTimeRemaining = PracticeTimeLimit - 3f;
        ResetRound();
        if (!InPractice && bridge != null) bridge.StartPipelineSession();
        ActualizarScoreComboUI();
        OnPipelineStarted?.Invoke();
    }

    private void ResetRound()
    {
        songTimer = 0f;
        practiceHoldStart.Clear();
        guidedNote = null;
        waitingForPracticeConfirmation = false;
        guidedPracticeHits = 0;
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
    }

    internal void OnDeckRestarted(int channel)
    {
        if (!InPractice || !isRunning || activeChart.referenceChannel != channel) return;

        practiceTimeRemaining = PracticeTimeLimit - 3f;
        ResetRound();
        OnPipelineStarted?.Invoke();
    }

    internal bool IsGuidedPracticeNote(PipelineNode node)
    {
        if (!InPractice) return false;

        int index = activeChart.nodes.IndexOf(node);
        return index >= 0 && index < GuidedStepCount;
    }

    private void PrepareCoopConsole()
    {
        if (djManager == null) return;

        foreach (var mapping in mapeoControlAObjeto)
        {
            var control = mapping.objetoControl;
            if (control is VR_Boton button)
            {
                button.ForceUnpress();
                continue;
            }
            if (control is not VR_Fader && control is not VR_Knob_Joystick) continue;
            if (control.TryGetComponent(out XRBaseInteractable interactable) && interactable.isSelected)
                interactable.interactionManager?.CancelInteractableSelection((IXRSelectInteractable)interactable);
            if (control is VR_Fader fader) fader.ResetFaderToDefault();
        }

        djManager.ResetConsoleForCoopRound();
        foreach (var selector in FindObjectsOfType<FXSelector>())
            if (selector.djManager == djManager) selector.ResetForRound();
    }

    private void PreparePracticeDecks()
    {
        djManager.StopSong(1);
        djManager.StopSong(2);
        if (djManager.deckChannel1 != null && djManager.deckChannel1.deckController != null)
            djManager.deckChannel1.deckController.ResetTransport();
        if (djManager.deckChannel2 != null && djManager.deckChannel2.deckController != null)
            djManager.deckChannel2.deckController.ResetTransport();
        djManager.ResetAllKnobs();
        if (FindMappedControl(DJControlTarget.VolFader_Ch1) is VR_Fader fader)
            fader.ResetFaderToDefault();
        if (FindMappedControl(DJControlTarget.EqHigh_Ch1) is VR_Knob_Joystick knob)
            knob.ResetKnobToDefault();
        djManager.SetVolumeCh1(0.5f);
        djManager.SetVolumeCh2(0.2f);
        djManager.SetCrossfader(activeChart.referenceChannel == 1 ? 0f : 1f);
    }

    public void AbortarPipeline()
    {
        if (InPractice) return;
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
        if (HeadsetSuspended || waitingForPracticeConfirmation) return;

        if (InPractice && guidedNote == null && (isCountingDown || isRunning))
        {
            practiceTimeRemaining -= Time.unscaledDeltaTime;
            if (isRunning && GuidedPhaseComplete && practiceTimeRemaining <= 0f)
            {
                CompleteUnresolvedNotes();
                return;
            }
        }

        if (!isRunning) return;

        if (!djManager.IsPipelineReference(referenceTrack) ||
            referenceTrack.getPlaybackState(out var playbackState) != FMOD.RESULT.OK ||
            playbackState == FMOD.Studio.PLAYBACK_STATE.STOPPED ||
            playbackState == FMOD.Studio.PLAYBACK_STATE.STOPPING)
        {
            CompleteUnresolvedNotes();
            return;
        }

        if (playbackState == FMOD.Studio.PLAYBACK_STATE.STARTING) return;
        referenceStarted = true;
        if (!TryReadSongTime(out float currentTime)) return;
        HoldGuidedNote(ref currentTime);

        if (currentTime < songTimer)
        {
            foreach (var node in activeChart.nodes)
            {
                if (!node.resaltadoActivado || node.isEvaluated) continue;
                node.resaltadoActivado = false;
                BuscarResaltable(node.targetControl)?.SetResaltado(false);
            }
            practiceHoldStart.Clear();
        }

        songTimer = currentTime;
        if (activeChart.roundEndTime > 0f && songTimer >= activeChart.roundEndTime)
        {
            CompleteUnresolvedNotes();
            return;
        }

        if (guidedNote != null)
        {
            PipelineNode waitingNote = guidedNote;
            Highlight(waitingNote);
            if (!DJPipelineRules.IsDiscrete(waitingNote.targetControl))
                EvaluatePracticeAnalog(waitingNote);
            CheckChartFinished();
            return;
        }

        foreach (var node in activeChart.nodes)
        {
            if (node.isEvaluated || !CanShowNote(node)) continue;

            if (songTimer > node.targetTime + node.timeWindow)
            {
                node.isEvaluated = true;
                ApplyChartAction(node, hit: false);
                OnNodeMissed(node);
            }
            else if (songTimer >= node.targetTime - anticipacionResaltado)
            {
                Highlight(node);
                if (InPractice && songTimer >= node.targetTime && !DJPipelineRules.IsDiscrete(node.targetControl))
                    EvaluatePracticeAnalog(node);
            }
        }

        CheckChartFinished();
    }

    private void HoldGuidedNote(ref float time)
    {
        if (!InPractice || GuidedPhaseComplete || guidedNote != null) return;

        for (int i = 0; i < GuidedStepCount; i++)
        {
            PipelineNode note = activeChart.nodes[i];
            if (note.isEvaluated) continue;

            float pauseTime = note.targetTime + note.timeWindow * 0.5f;
            if (time < pauseTime || referenceTrack.setPaused(true) != FMOD.RESULT.OK) return;

            guidedNote = note;
            if (time > note.targetTime + note.timeWindow)
                referenceTrack.setTimelinePosition(Mathf.RoundToInt(pauseTime * 1000f));
            time = pauseTime;
            return;
        }
    }

    private void Highlight(PipelineNode note)
    {
        note.resaltadoActivado = true;
        ActualizarColorPorValorActual(note);
    }

    private void ApplyChartAction(PipelineNode note, bool hit)
    {
        if (note.targetControl == DJControlTarget.LoopToggle_Ch1 && note.loopStep != PipelineLoopStep.None &&
            (InPractice || hit || note.loopStep == PipelineLoopStep.Exit))
        {
            djManager.ApplyPipelineLoopStep(note.loopStep, note.targetTime, resumeChartPosition: !InPractice);
        }

        if (!hit && activeChart.allowReferenceTempo && note.targetControl == DJControlTarget.ResetTempo_Ch1 &&
            FindMappedControl(DJControlTarget.TempoFader_Ch1) is VR_Fader tempoFader)
        {
            tempoFader.ResetFaderToDefault();
        }
    }

    private void CompleteUnresolvedNotes()
    {
        foreach (var node in activeChart.nodes)
        {
            if (node.isEvaluated) continue;
            node.isEvaluated = true;
            OnNodeMissed(node);
        }
        CheckChartFinished(force: true);
    }

    private void EvaluatePracticeAnalog(PipelineNode node)
    {
        if (!TryGetAnalogLevel(FindMappedControl(node.targetControl), out int level) ||
            Mathf.Abs(level - node.targetLevel) > node.levelTolerance)
        {
            practiceHoldStart.Remove(node);
            return;
        }

        if (!practiceHoldStart.TryGetValue(node, out float heldSince))
        {
            practiceHoldStart[node] = Time.unscaledTime;
            return;
        }

        if (Time.unscaledTime - heldSince < PracticeTargetHold) return;
        node.isEvaluated = true;
        OnNodeHit(node, level);
    }

    private bool TryReadSongTime(out float currentTime)
    {
        currentTime = songTimer;
        if (HeadsetSuspended || waitingForPracticeConfirmation) return false;
        if (guidedNote != null) return true;
        if (referenceTrack.getPaused(out bool paused) != FMOD.RESULT.OK || paused ||
            !djManager.TryGetPipelinePositionMs(referenceTrack, out int positionMs))
            return false;

        currentTime = positionMs / 1000f;
        return true;
    }

    private void CheckChartFinished(bool force = false)
    {
        if (!force && activeChart.roundEndTime > songTimer) return;

        foreach (var node in activeChart.nodes)
        {
            if (!node.isEvaluated) return;
        }

        isRunning = false;
        chartFinished = true;
        guidedNote = null;
        if (activeChart.roundEndTime > 0f) djManager.StopPipelineReference();
        else djManager.EndPipelineReference();

        if (InPractice)
        {
            djManager.StopSong(1);
            djManager.StopSong(2);
            OnPracticeFinished?.Invoke();
        }
        else if (bridge != null) bridge.FinishPipelineSession(currentScore);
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
        if (InPractice && !discrete) return;

        for (int i = 0; i < activeChart.nodes.Count; i++)
        {
            PipelineNode node = activeChart.nodes[i];

            if (node.isEvaluated || !CanShowNote(node) || (guidedNote != null && node != guidedNote)) continue;

            if (node.targetControl == control)
            {
                if (!discrete && inputTime >= node.targetTime - anticipacionResaltado && inputTime <= node.targetTime + node.timeWindow)
                {
                    BuscarResaltable(control)?.SetProximidadColor(DJPipelineRules.ControlProximity(playerLevel, node.targetLevel));
                }

                float windowStart = InPractice ? node.targetTime : node.targetTime - 0.15f;
                bool timeValid = inputTime >= windowStart && inputTime <= node.targetTime + node.timeWindow;
                bool levelValid = discrete || (Mathf.Abs(playerLevel - node.targetLevel) <= node.levelTolerance);

                if (timeValid && levelValid)
                {
                    node.isEvaluated = true;
                    ApplyChartAction(node, hit: true);
                    OnNodeHit(node, playerLevel);
                    return;
                }
            }
        }
    }

    private static bool TryGetAnalogLevel(MonoBehaviour control, out int level)
    {
        float value;
        if (control is VR_Knob_Joystick knob) value = knob.CurrentNormalizedValue;
        else if (control is VR_Fader fader) value = fader.currentValue;
        else
        {
            level = 0;
            return false;
        }

        level = DJPipelineRules.ControlLevel(value);
        return true;
    }

    private void ActualizarColorPorValorActual(PipelineNode node)
    {
        MonoBehaviour control = FindMappedControl(node.targetControl);
        if (!(control is IResaltable resaltable)) return;

        if (TryGetAnalogLevel(control, out int level))
            resaltable.SetProximidadColor(DJPipelineRules.ControlProximity(level, node.targetLevel));
        else
            resaltable.SetResaltado(true);
    }

    private void OnNodeHit(PipelineNode node, int levelReached)
    {
        if (IsGuidedPracticeNote(node))
        {
            guidedPracticeHits++;
        }

        currentCombo++;
        currentScore += 100 * currentCombo;
        Debug.Log($"<color=green>[HIT!]</color> Control: {node.targetControl} | Nivel Objetivo: {node.targetLevel} | Alcanzado: {levelReached} | Combo: {currentCombo}");
        if (!InPractice && bridge != null) bridge.SendPipelineHit(node.targetControl);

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

        if (guidedNote == node)
        {
            guidedNote = null;
            if (!waitingForPracticeConfirmation && !HeadsetSuspended)
                referenceTrack.setPaused(false);
        }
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