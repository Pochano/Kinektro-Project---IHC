using UnityEngine;

public class DJ_DeckController : MonoBehaviour
{
    [Header("Configuración de Canal")]
    [Tooltip("1 para el plato izquierdo (Ch1), 2 para el plato derecho (Ch2)")]
    public int channelNumber = 1;

    [Header("Referencias Principales")]
    public DJ_Manager djManager;

    [Header("Configuración de Pista")]
    public int defaultSongIndex = 0;
    public int currentSongIndex = -1;

    [Header("Botón Play/Pause 3D")]
    public VR_Boton playButton;

    [Header("Fader de Pitch Asociado")]
    [Tooltip("Arrastra aquí el GameObject de la palanca de tempo del canal")]
    public GameObject pitchFader;

    [Header("Visuales del Botón Loop")]
    public MeshRenderer loopButtonRenderer;
    public Color colorOff = Color.gray;
    public Color colorRecording = Color.yellow;
    public Color colorActive = Color.green;

    private bool isPlaying = false;

    void Start()
    {
        if (djManager == null) djManager = FindObjectOfType<DJ_Manager>();
    }

    public void LoadVinylTrack(int trackID)
    {
        currentSongIndex = trackID - 1;
        Debug.Log($"[Deck Ch{channelNumber}] Pista cargada: Índice {currentSongIndex} (TrackID: {trackID})");
    }

    public void UnloadVinylTrack()
    {
        currentSongIndex = -1;
        isPlaying = false;
        Debug.Log($"[Deck Ch{channelNumber}] Vinilo removido.");
    }

    internal void NotifyPipelinePlaybackStarted()
    {
        isPlaying = true;
        if (playButton != null) playButton.SetToggleState(true);
    }

    internal void ResetTransport()
    {
        isPlaying = false;
        if (playButton != null) playButton.ForceUnpress();
        UpdateLoopButtonVisual(DJ_Manager.LoopState.Off);
    }

    public void OnPlayButtonPressed()
    {
        if (djManager == null || TransportControlsLocked())
        {
            if (playButton != null) playButton.SetToggleState(isPlaying);
            return;
        }

        int songToPlay = (currentSongIndex >= 0) ? currentSongIndex : defaultSongIndex;

        if (!isPlaying)
        {
            if (DJPipelineEvaluator.Instance?.UsaVinilosOficiales == true)
                djManager.ReanudarViniloPipeline(channelNumber);
            else
                djManager.PlaySong(channelNumber, songToPlay);
            isPlaying = true;
        }
        else
        {
            djManager.TogglePlayPause(channelNumber);
            isPlaying = false;
        }

        // Notificación al Tutorial
        if (TutorialManager.Instance != null) TutorialManager.Instance.OnPlayToggle(isPlaying);
    }

    public void OnCueButtonPressed()
    {
        if (djManager == null || TransportControlsLocked()) return;

        DJPipelineEvaluator evaluator = DJPipelineEvaluator.Instance;
        if (evaluator != null && evaluator.HeadsetSuspended) return;

        int songToPlay = currentSongIndex >= 0 ? currentSongIndex : defaultSongIndex;
        if (!djManager.RestartSongFromCue(channelNumber, songToPlay)) return;

        isPlaying = true;
        if (playButton != null) playButton.SetToggleState(true);
        UpdateLoopButtonVisual(DJ_Manager.LoopState.Off);
        if (evaluator != null) evaluator.OnDeckRestarted(channelNumber);

        if (TutorialManager.Instance != null) TutorialManager.Instance.OnCuePressed();
        Debug.Log($"[Deck Ch{channelNumber}] CUE: reproduciendo desde el inicio.");
    }

    // --- CONTROL DE LOOP 3 ESTADOS ---

    public void OnLoopButtonPressed()
    {
        // A locked chart drives the loop from its IN, OUT and FIN notes.
        if (djManager == null || DJPipelineEvaluator.Instance?.InPractice == true ||
            DJPipelineEvaluator.Instance?.UsaVinilosOficiales == true || TransportControlsLocked()) return;

        DJ_Manager.LoopState currentLoopState = djManager.HandleLoopButton(channelNumber);
        UpdateLoopButtonVisual(currentLoopState);

        // Notificación al Tutorial usando la variable declarada arriba
        if (TutorialManager.Instance != null)
        {
            TutorialManager.Instance.OnLoopStateChanged((int)currentLoopState);
        }
    }

    private bool TransportControlsLocked()
    {
        var evaluator = DJPipelineEvaluator.Instance;
        if (evaluator?.UsaVinilosOficiales == true &&
            (!djManager.HayViniloSonandoPipeline(channelNumber) || evaluator.EsperaViniloProgramado(channelNumber))) return true;
        if (djManager.IsChartReferenceTransportLocked(channelNumber) || evaluator?.CoopCountdownPending == true)
            return true;
        return evaluator != null && evaluator.InPractice &&
            (evaluator.PracticeControlsLocked || channelNumber != evaluator.activeChart.referenceChannel);
    }

    internal void UpdateLoopButtonVisual(DJ_Manager.LoopState state)
    {
        if (loopButtonRenderer == null) return;

        switch (state)
        {
            case DJ_Manager.LoopState.Off:
                loopButtonRenderer.material.color = colorOff;
                break;
            case DJ_Manager.LoopState.RecordingIn:
                loopButtonRenderer.material.color = colorRecording;
                break;
            case DJ_Manager.LoopState.Active:
                loopButtonRenderer.material.color = colorActive;
                break;
        }
    }

    // --- RESET DE TEMPO / PITCH ---

    public void OnResetTempoButtonPressed()
    {
        if (djManager == null) return;

        // 1. Reset de audio FMOD y refresco de pantalla UI BPM
        djManager.ResetTempo(channelNumber);

        // 2. Reset físico del fader 3D
        if (pitchFader != null)
        {
            var faderScript = pitchFader.GetComponent<VR_Fader>();
            if (faderScript != null)
            {
                faderScript.ResetFaderToDefault();
            }
            else
            {
                pitchFader.SendMessage("ResetFaderToDefault", SendMessageOptions.DontRequireReceiver);
            }
        }

        Debug.Log($"[Deck Ch{channelNumber}] Tempo, Fader 3D y UI de BPM reseteados a neutro.");
    }
}