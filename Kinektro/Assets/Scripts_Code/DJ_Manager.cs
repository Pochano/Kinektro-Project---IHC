using UnityEngine;
using FMODUnity;

public class DJ_Manager : MonoBehaviour
{
    [Header("Master Beatbar Visualizer")]
    public FuserBeatbarUI fuserBeatbarUI;

    [Header("Referencias a Platos (Turntables)")]
    public TurntableDeck deckChannel1;
    public TurntableDeck deckChannel2;

    [Header("Botones de Canciones (Compatibilidad)")]
    public VR_Boton[] songButtons;

    [Header("Eventos FMOD (Lista de Canciones)")]
    public EventReference[] songEvents;

    [Header("Referencias a Perillas")]
    public VR_Knob_Joystick[] djKnobs;

    [Header("Estado Canal 1")]
    [Range(0f, 1f)] public float currentCh1Volume = 1f;
    [Range(0f, 1f)] public float currentCh1Gain = 1f;
    public float currentCh1Pitch = 1f;
    private FMOD.Studio.EventInstance songInstanceCh1;
    public int currentSongIndexCh1 = -1;

    [Header("Estado Canal 2")]
    [Range(0f, 1f)] public float currentCh2Volume = 1f;
    [Range(0f, 1f)] public float currentCh2Gain = 1f;
    public float currentCh2Pitch = 1f;
    private FMOD.Studio.EventInstance songInstanceCh2;
    public int currentSongIndexCh2 = -1;

    [Header("Crossfader (0 = Ch1 Full, 0.5 = Centro, 1 = Ch2 Full)")]
    [Range(0f, 1f)] public float crossfaderValue = 0.5f;

    // --- MÁQUINA DE ESTADOS DE LOOP ---
    public enum LoopState { Off, RecordingIn, Active }

    [Header("Estado Loop Canal 1")]
    public LoopState loopStateCh1 = LoopState.Off;
    private int loopStartMsCh1 = -1;
    private int loopEndMsCh1 = -1;

    [Header("Estado Loop Canal 2")]
    public LoopState loopStateCh2 = LoopState.Off;
    private int loopStartMsCh2 = -1;
    private int loopEndMsCh2 = -1;
    private int pipelineReferenceChannel;
    private bool fixedPipelineClock;
    private bool allowPipelineTempo;
    private int pipelineLoopOffsetMs;
    private bool detenerTrasEfectos;

    private bool IsFixedClockChannel(int channel) => fixedPipelineClock && channel == pipelineReferenceChannel;

    internal bool IsChartReferenceTransportLocked(int channel) =>
        IsFixedClockChannel(channel) && DJPipelineEvaluator.Instance?.InPractice != true;

    internal void ResetConsoleForCoopRound()
    {
        detenerTrasEfectos = false;
        CancelarEfectosPorPose();
        EndPipelineReference();
        StopSong(1);
        StopSong(2);
        deckChannel1?.deckController?.ResetTransport();
        deckChannel2?.deckController?.ResetTransport();
        if (songButtons != null)
        {
            foreach (var button in songButtons)
                if (button != null) button.ForceUnpress();
        }

        ResetAllKnobs();
        SetVolumeCh1(0.5f);
        SetVolumeCh2(0.5f);
        SetGainCh1(0.5f);
        SetGainCh2(0.5f);
        SetPitch(1, 0.5f);
        SetPitch(2, 0.5f);
        SetCrossfader(0.5f);
    }

    private FMOD.Studio.EventInstance pausedByHeadsetCh1;
    private FMOD.Studio.EventInstance pausedByHeadsetCh2;

    void Start()
    {
        if (!RuntimeManager.HasBankLoaded("Master"))
        {
            RuntimeManager.LoadBank("Master", true);
        }
    }

    void Update()
    {
        ProcessLoop(1, songInstanceCh1, loopStateCh1 == LoopState.Active, loopStartMsCh1, loopEndMsCh1);
        ProcessLoop(2, songInstanceCh2, loopStateCh2 == LoopState.Active, loopStartMsCh2, loopEndMsCh2);
        RevertirEfectosVencidos();
        if (detenerTrasEfectos && !efectosPorPose[0].Activo && !efectosPorPose[1].Activo)
        {
            detenerTrasEfectos = false;
            StopSong(1);
            StopSong(2);
        }
    }

    internal void CerrarAudioOficial() => detenerTrasEfectos = true;

    private void ProcessLoop(int channel, FMOD.Studio.EventInstance instance, bool isLoopActive, int startMs, int endMs)
    {
        if (!isLoopActive || !instance.isValid() || startMs < 0 || endMs <= startMs) return;

        if (instance.getTimelinePosition(out int currentPos) != FMOD.RESULT.OK || currentPos < endMs)
            return;

        bool usaRelojDePista = IsFixedClockChannel(channel);
        if (usaRelojDePista || DJPipelineEvaluator.Instance?.UsaVinilosOficiales == true)
        {
            if (instance.getPaused(out bool paused) != FMOD.RESULT.OK || paused) return;

            int seekPosition = startMs + (currentPos - endMs) % (endMs - startMs);
            if (instance.setTimelinePosition(seekPosition) == FMOD.RESULT.OK && usaRelojDePista)
            {
                RuntimeManager.StudioSystem.flushCommands();
                pipelineLoopOffsetMs += currentPos - seekPosition;
            }
            return;
        }

        instance.setTimelinePosition(startMs);
    }

    internal void ApplyPipelineLoopStep(PipelineLoopStep step, float markerTime, bool resumeChartPosition)
    {
        if (!IsFixedClockChannel(1)) return;

        int markerMs = Mathf.RoundToInt(markerTime * 1000f) - pipelineLoopOffsetMs;
        switch (step)
        {
            case PipelineLoopStep.In:
                loopStartMsCh1 = markerMs;
                loopStateCh1 = LoopState.RecordingIn;
                break;
            case PipelineLoopStep.Out:
                if (loopStateCh1 == LoopState.RecordingIn && markerMs > loopStartMsCh1)
                {
                    loopEndMsCh1 = markerMs;
                    loopStateCh1 = LoopState.Active;
                }
                break;
            case PipelineLoopStep.Exit:
                ClearLoop(1);
                if (resumeChartPosition) ResumeChartPosition();
                break;
        }
    }

    // --- CONTROL DEL LOOP EN 3 ESTADOS ---

    private void ResumeChartPosition()
    {
        if (pipelineLoopOffsetMs == 0 || !songInstanceCh1.isValid() ||
            !TryGetPipelinePositionMs(songInstanceCh1, out int chartPositionMs))
            return;

        // Rejoin the authored phrase after the repetition, keeping later notes on the song.
        if (songInstanceCh1.setTimelinePosition(chartPositionMs) != FMOD.RESULT.OK) return;
        RuntimeManager.StudioSystem.flushCommands();
        pipelineLoopOffsetMs = 0;
    }

    internal void AplicarLoopOficial(int canal, PipelineLoopStep paso, int posicion)
    {
        var plato = canal == 1 ? deckChannel1 : deckChannel2;
        if (paso == PipelineLoopStep.None)
        {
            plato?.deckController?.UpdateLoopButtonVisual(HandleLoopButton(canal));
            return;
        }
        if (paso == PipelineLoopStep.Exit)
        {
            ClearLoop(canal);
            plato?.deckController?.UpdateLoopButtonVisual(LoopState.Off);
            SincronizarViniloOficial(canal, posicion);
            return;
        }

        if (posicion < 0 || !GetSongInstance(canal).isValid()) return;
        ref LoopState estado = ref (canal == 1 ? ref loopStateCh1 : ref loopStateCh2);
        ref int inicio = ref (canal == 1 ? ref loopStartMsCh1 : ref loopStartMsCh2);
        ref int fin = ref (canal == 1 ? ref loopEndMsCh1 : ref loopEndMsCh2);
        if (paso == PipelineLoopStep.In)
        {
            inicio = posicion;
            fin = -1;
            estado = LoopState.RecordingIn;
        }
        else if (estado == LoopState.RecordingIn && posicion > inicio)
        {
            fin = posicion;
            estado = LoopState.Active;
        }
        plato?.deckController?.UpdateLoopButtonVisual(estado);
    }

    internal void SincronizarViniloOficial(int canal, int posicionMs)
    {
        if (posicionMs < 0) return;
        var instancia = GetSongInstance(canal);
        if (!instancia.isValid() ||
            instancia.getTimelinePosition(out int actualMs) != FMOD.RESULT.OK ||
            Mathf.Abs(actualMs - posicionMs) <= 35) return;
        instancia.setTimelinePosition(posicionMs);
    }

    public LoopState HandleLoopButton(int channel)
    {
        if (IsFixedClockChannel(channel)) return LoopState.Off;

        FMOD.Studio.EventInstance instance = (channel == 1) ? songInstanceCh1 : songInstanceCh2;
        if (!instance.isValid()) return LoopState.Off;

        instance.getTimelinePosition(out int currentPos);

        if (channel == 1)
        {
            switch (loopStateCh1)
            {
                case LoopState.Off:
                    loopStartMsCh1 = currentPos;
                    loopStateCh1 = LoopState.RecordingIn;
                    Debug.Log($"[Ch1 Loop] Entrada A fijada en: {loopStartMsCh1} ms. Esperando Salida B...");
                    return LoopState.RecordingIn;

                case LoopState.RecordingIn:
                    if (currentPos > loopStartMsCh1)
                    {
                        loopEndMsCh1 = currentPos;
                        loopStateCh1 = LoopState.Active;
                        Debug.Log($"[Ch1 Loop] Salida B fijada en: {loopEndMsCh1} ms. ¡BUCLE ACTIVADO!");
                        return LoopState.Active;
                    }
                    return LoopState.RecordingIn;

                case LoopState.Active:
                    loopStateCh1 = LoopState.Off;
                    loopStartMsCh1 = -1;
                    loopEndMsCh1 = -1;
                    Debug.Log($"[Ch1 Loop] Bucle DESACTIVADO. Canción continúa desde posición actual.");
                    return LoopState.Off;
            }
        }
        else if (channel == 2)
        {
            switch (loopStateCh2)
            {
                case LoopState.Off:
                    loopStartMsCh2 = currentPos;
                    loopStateCh2 = LoopState.RecordingIn;
                    Debug.Log($"[Ch2 Loop] Entrada A fijada en: {loopStartMsCh2} ms. Esperando Salida B...");
                    return LoopState.RecordingIn;

                case LoopState.RecordingIn:
                    if (currentPos > loopStartMsCh2)
                    {
                        loopEndMsCh2 = currentPos;
                        loopStateCh2 = LoopState.Active;
                        Debug.Log($"[Ch2 Loop] Salida B fijada en: {loopEndMsCh2} ms. ¡BUCLE ACTIVADO!");
                        return LoopState.Active;
                    }
                    return LoopState.RecordingIn;

                case LoopState.Active:
                    loopStateCh2 = LoopState.Off;
                    loopStartMsCh2 = -1;
                    loopEndMsCh2 = -1;
                    Debug.Log($"[Ch2 Loop] Bucle DESACTIVADO. Canción continúa desde posición actual.");
                    return LoopState.Off;
            }
        }

        return LoopState.Off;
    }

    // --- CONTROL DEL MASTER BEATBAR ---

    public void UpdateMasterBeatbar()
    {
        if (fuserBeatbarUI == null) return;

        if (pipelineReferenceChannel != 0)
        {
            FMOD.Studio.EventInstance reference = GetSongInstance(pipelineReferenceChannel);
            fuserBeatbarUI.LinkFMODInstance(reference);
            fuserBeatbarUI.SetPlayingState(reference.isValid());
        }
        else if (deckChannel1 != null && deckChannel1.currentVinyl != null && songInstanceCh1.isValid())
        {
            fuserBeatbarUI.LinkFMODInstance(songInstanceCh1);
            fuserBeatbarUI.SetPlayingState(true);
        }
        else if (deckChannel2 != null && deckChannel2.currentVinyl != null && songInstanceCh2.isValid())
        {
            fuserBeatbarUI.LinkFMODInstance(songInstanceCh2);
            fuserBeatbarUI.SetPlayingState(true);
        }
        else
        {
            fuserBeatbarUI.SetPlayingState(false);
        }
    }

    // --- MÉTODOS COMPATIBLES CON SCRIPTS ANTIGUOS ---

    public void PlaySong(int songIndex) => PlaySong(1, songIndex);
    public void TogglePlayPause() => TogglePlayPause(1);
    public void StopCurrentSong() => StopSong(1);

    public void SetGain(float value) => SetGainCh1(value);
    public void SetVolume(float value) => SetVolumeCh1(value);
    public void SetEQLow(float value) => SetEQLow(1, value);
    public void SetEQMid(float value) => SetEQMid(1, value);
    public void SetEQHigh(float value) => SetEQHigh(1, value);

    public void SetKinectParameter(string parameterName, float value)
    {
        if (songInstanceCh1.isValid()) songInstanceCh1.setParameterByName(parameterName, value);
        if (songInstanceCh2.isValid()) songInstanceCh2.setParameterByName(parameterName, value);
    }

    public void FastForward() => SeekTimeline(1, 15000);
    public void Rewind() => SeekTimeline(1, -15000);

    private void SeekTimeline(int channel, int deltaMs)
    {
        if (IsFixedClockChannel(channel)) return;

        FMOD.Studio.EventInstance instance = (channel == 1) ? songInstanceCh1 : songInstanceCh2;
        if (!instance.isValid()) return;

        instance.getTimelinePosition(out int currentPos);
        int targetPos = Mathf.Max(0, currentPos + deltaMs);

        instance.setTimelinePosition(targetPos);
        RuntimeManager.StudioSystem.flushCommands();
    }

    public void ResetAllKnobs()
    {
        if (djKnobs == null) return;
        foreach (var knob in djKnobs)
        {
            if (knob != null) knob.ResetKnobToDefault();
        }
    }

    // --- CONTROL DE PITCH / TEMPO ---

    public void SetPitchCh1(float faderNormalizedValue) => SetPitch(1, faderNormalizedValue);
    public void SetPitchCh2(float faderNormalizedValue) => SetPitch(2, faderNormalizedValue);

    public void SetPitch(int channel, float faderNormalizedValue)
    {
        if (IsFixedClockChannel(channel) && !allowPipelineTempo) return;

        float speedMultiplier = TempoMultiplier(faderNormalizedValue);

        if (channel == 1)
        {
            currentCh1Pitch = speedMultiplier;
            if (songInstanceCh1.isValid()) songInstanceCh1.setPitch(currentCh1Pitch);
        }
        else if (channel == 2)
        {
            currentCh2Pitch = speedMultiplier;
            if (songInstanceCh2.isValid()) songInstanceCh2.setPitch(currentCh2Pitch);
        }

        UpdateMasterBeatbar();
    }

    internal static float TempoMultiplier(float faderValue) => Mathf.Lerp(0.5f, 1.5f, Mathf.Clamp01(faderValue));

    public void ResetTempo(int channel)
    {
        SetPitch(channel, 0.5f);
        UpdateMasterBeatbar();
        Debug.Log($"[Ch{channel}] Tempo reseteado a 1.0x y UI actualizada.");
    }

    // --- REPRODUCCIÓN MULTI-CANAL ---

    private FMOD.Studio.EventInstance GetSongInstance(int channel) =>
        channel == 1 ? songInstanceCh1 : songInstanceCh2;

    public bool TryStartPipelineReference(int channel, out FMOD.Studio.EventInstance reference,
        EventReference track = default, bool fixedClock = false, bool allowTempoChanges = false)
    {
        reference = default;
        if (channel != 1 && channel != 2) return false;

        TurntableDeck deck = channel == 1 ? deckChannel1 : deckChannel2;
        int songIndex = channel == 1 ? currentSongIndexCh1 : currentSongIndexCh2;
        DJ_DeckController controller = deck != null ? deck.deckController : null;
        if (songIndex < 0 && controller != null)
            songIndex = controller.currentSongIndex >= 0 ? controller.currentSongIndex : controller.defaultSongIndex;
        if (songIndex < 0) songIndex = 0;
        if (!track.IsNull)
        {
            songIndex = songEvents != null
                ? System.Array.FindIndex(songEvents, entry => entry.Guid.Equals(track.Guid))
                : -1;
        }

        if (fixedClock) SetPitch(channel, 0.5f);
        pipelineReferenceChannel = channel;
        PlaySong(channel, songIndex, restart: true, track: track);
        reference = GetSongInstance(channel);
        if (reference.isValid())
        {
            fixedPipelineClock = fixedClock;
            allowPipelineTempo = allowTempoChanges;
            if (controller != null) controller.NotifyPipelinePlaybackStarted();
            return true;
        }

        EndPipelineReference();
        return false;
    }

    public bool IsPipelineReference(FMOD.Studio.EventInstance instance) =>
        pipelineReferenceChannel != 0 && GetSongInstance(pipelineReferenceChannel).handle == instance.handle;

    internal bool TryGetPipelinePositionMs(FMOD.Studio.EventInstance instance, out int positionMs)
    {
        if (instance.getTimelinePosition(out positionMs) != FMOD.RESULT.OK) return false;
        positionMs += pipelineLoopOffsetMs;
        return true;
    }

    public void EndPipelineReference()
    {
        fixedPipelineClock = false;
        allowPipelineTempo = false;
        pipelineLoopOffsetMs = 0;
        pipelineReferenceChannel = 0;
        UpdateMasterBeatbar();
    }

    internal void StopPipelineReference()
    {
        int channel = pipelineReferenceChannel;
        EndPipelineReference();
        if (channel == 0) return;

        StopSong(channel);
        TurntableDeck deck = channel == 1 ? deckChannel1 : deckChannel2;
        deck?.deckController?.ResetTransport();
    }

    public void PlaySong(int channel, int songIndex)
    {
        if (!IsFixedClockChannel(channel)) PlaySong(channel, songIndex, restart: false);
    }

    internal bool HayViniloSonandoPipeline(int canal) => GetSongInstance(canal).isValid();

    internal void ReanudarViniloPipeline(int canal)
    {
        var instancia = GetSongInstance(canal);
        if (instancia.isValid()) instancia.setPaused(false);
    }

    internal void ReproducirViniloPipeline(int canal, int indice, EventReference pista, float origen, float retraso)
    {
        float velocidad = canal == 1 ? currentCh1Pitch : currentCh2Pitch;
        int posicion = Mathf.RoundToInt((origen + retraso * velocidad) * 1000f);
        PlaySong(canal, indice, restart: true, track: pista, posicionInicialMs: posicion, reiniciarPerillas: false);
        var plato = canal == 1 ? deckChannel1 : deckChannel2;
        plato?.deckController?.NotifyPipelinePlaybackStarted();
        EfectoPorPose pendiente = efectosEnEsperaDeVinilo[canal - 1];
        efectosEnEsperaDeVinilo[canal - 1] = default;
        if (pendiente.Tipo != EfectoPose.None) AplicarEfectoPorPose(pendiente);
    }

    private static void ComenzarPista(FMOD.Studio.EventInstance instancia, int posicionInicialMs)
    {
        if (posicionInicialMs > 0)
        {
            if (instancia.getDescription(out var evento) == FMOD.RESULT.OK &&
                evento.getLength(out int duracion) == FMOD.RESULT.OK && duracion > 0)
                posicionInicialMs = Mathf.Min(posicionInicialMs, duracion - 1);
            instancia.setTimelinePosition(posicionInicialMs);
        }
        instancia.start();
    }

    private void PlaySong(int channel, int songIndex, bool restart, EventReference track = default,
        int posicionInicialMs = 0, bool reiniciarPerillas = true)
    {
        if (track.IsNull)
        {
            if (songEvents == null || songIndex < 0 || songIndex >= songEvents.Length || songEvents[songIndex].IsNull)
                return;
            track = songEvents[songIndex];
        }

        if (channel == 1)
        {
            if (!restart && currentSongIndexCh1 == songIndex && songInstanceCh1.isValid())
            {
                TogglePlayPause(1);
                return;
            }

            if (songButtons != null)
            {
                for (int i = 0; i < songButtons.Length; i++)
                {
                    if (i != songIndex && songButtons[i] != null) songButtons[i].ForceUnpress();
                }
            }

            StopSong(1);
            currentSongIndexCh1 = songIndex;
            songInstanceCh1 = RuntimeManager.CreateInstance(track);
            songInstanceCh1.setPitch(currentCh1Pitch);
            ComenzarPista(songInstanceCh1, posicionInicialMs);
            if (reiniciarPerillas) ResetAllKnobs();
        }
        else if (channel == 2)
        {
            if (!restart && currentSongIndexCh2 == songIndex && songInstanceCh2.isValid())
            {
                TogglePlayPause(2);
                return;
            }

            StopSong(2);
            currentSongIndexCh2 = songIndex;
            songInstanceCh2 = RuntimeManager.CreateInstance(track);
            songInstanceCh2.setPitch(currentCh2Pitch);
            ComenzarPista(songInstanceCh2, posicionInicialMs);
        }

        UpdateAudioOutputVolumes();
        UpdateMasterBeatbar();
    }

    public void TogglePlayPause(int channel)
    {
        if (IsFixedClockChannel(channel)) return;

        FMOD.Studio.EventInstance instance = (channel == 1) ? songInstanceCh1 : songInstanceCh2;

        if (!instance.isValid() && channel == 1)
        {
            PlaySong(1, 0);
            return;
        }

        if (instance.isValid())
        {
            instance.getPaused(out bool isPaused);
            instance.setPaused(!isPaused);
        }
    }

    public bool RestartSongFromCue(int channel, int fallbackSongIndex)
    {
        if ((channel != 1 && channel != 2) || IsChartReferenceTransportLocked(channel)) return false;

        FMOD.Studio.EventInstance instance = GetSongInstance(channel);
        if (!instance.isValid())
        {
            PlaySong(channel, fallbackSongIndex, restart: true);
            instance = GetSongInstance(channel);
        }

        if (!instance.isValid() || instance.getPlaybackState(out var state) != FMOD.RESULT.OK)
            return false;

        if ((state == FMOD.Studio.PLAYBACK_STATE.STOPPED ||
             state == FMOD.Studio.PLAYBACK_STATE.STOPPING) && instance.start() != FMOD.RESULT.OK)
            return false;

        if (instance.setTimelinePosition(0) != FMOD.RESULT.OK ||
            instance.setPaused(false) != FMOD.RESULT.OK)
            return false;

        ClearLoop(channel);
        if (channel == pipelineReferenceChannel) pipelineLoopOffsetMs = 0;
        RuntimeManager.StudioSystem.flushCommands();
        return true;
    }

    private void ClearLoop(int channel)
    {
        if (channel == 1)
        {
            loopStateCh1 = LoopState.Off;
            loopStartMsCh1 = loopEndMsCh1 = -1;
        }
        else if (channel == 2)
        {
            loopStateCh2 = LoopState.Off;
            loopStartMsCh2 = loopEndMsCh2 = -1;
        }
    }

    public void StopSong(int channel)
    {
        if (IsFixedClockChannel(channel)) return;
        EfectoTemporal efecto = ObtenerEfectoTemporal(channel);
        if (efecto != null) RestaurarEfectoPorPose(efecto);

        FMOD.Studio.EventInstance instance = (channel == 1) ? songInstanceCh1 : songInstanceCh2;

        if (instance.isValid())
        {
            instance.stop(FMOD.Studio.STOP_MODE.ALLOWFADEOUT);
            instance.release();
        }

        if (channel == 1)
        {
            currentSongIndexCh1 = -1;
            songInstanceCh1 = default;
        }
        else if (channel == 2)
        {
            currentSongIndexCh2 = -1;
            songInstanceCh2 = default;
        }

        ClearLoop(channel);
        UpdateMasterBeatbar();
    }

    internal void SetHeadsetPaused(bool paused)
    {
        SetHeadsetPauseOnDeck(songInstanceCh1, paused, ref pausedByHeadsetCh1);
        SetHeadsetPauseOnDeck(songInstanceCh2, paused, ref pausedByHeadsetCh2);
    }

    private static void SetHeadsetPauseOnDeck(FMOD.Studio.EventInstance current, bool pause,
        ref FMOD.Studio.EventInstance pausedByHeadset)
    {
        if (pause)
        {
            if (current.isValid() && current.getPaused(out bool wasPaused) == FMOD.RESULT.OK &&
                !wasPaused && current.setPaused(true) == FMOD.RESULT.OK)
                pausedByHeadset = current;
        }
        else
        {
            if (pausedByHeadset.handle == current.handle && current.isValid()) current.setPaused(false);
            pausedByHeadset = default;
        }
    }

    // --- CONTROLES DE VOLUMEN Y CROSSFADER ---

    public void SetVolumeCh1(float value) { currentCh1Volume = Mathf.Clamp01(value); UpdateAudioOutputVolumes(); }
    public void SetVolumeCh2(float value) { currentCh2Volume = Mathf.Clamp01(value); UpdateAudioOutputVolumes(); }
    public void SetGainCh1(float value) { currentCh1Gain = Mathf.Clamp01(value); UpdateAudioOutputVolumes(); }
    public void SetGainCh2(float value) { currentCh2Gain = Mathf.Clamp01(value); UpdateAudioOutputVolumes(); }

    public void SetCrossfader(float value)
    {
        crossfaderValue = Mathf.Clamp01(value);
        UpdateAudioOutputVolumes();
    }

    private void UpdateAudioOutputVolumes()
    {
        float crossCh1Factor = Mathf.Clamp01((1f - crossfaderValue) * 2f);
        float crossCh2Factor = Mathf.Clamp01(crossfaderValue * 2f);

        float finalCh1 = currentCh1Volume * currentCh1Gain * crossCh1Factor;
        float finalCh2 = currentCh2Volume * currentCh2Gain * crossCh2Factor;

        if (songInstanceCh1.isValid()) songInstanceCh1.setVolume(finalCh1);
        if (songInstanceCh2.isValid()) songInstanceCh2.setVolume(finalCh2);
    }

    // --- EQ MULTI-CANAL ---

    public void SetEQLow(int channel, float value) => ApplyEQParameter(channel, "Low", value);
    public void SetEQMid(int channel, float value) => ApplyEQParameter(channel, "Mid", value);
    public void SetEQHigh(int channel, float value) => ApplyEQParameter(channel, "High", value);

    private void ApplyEQParameter(int channel, string paramName, float normalizedValue)
    {
        FMOD.Studio.EventInstance instance = (channel == 1) ? songInstanceCh1 : songInstanceCh2;
        if (!instance.isValid()) return;

        float clampedValue = Mathf.Clamp01(normalizedValue);
        float dbValue = (clampedValue < 0.5f)
            ? Mathf.Lerp(-80f, 0f, clampedValue * 2f)
            : Mathf.Lerp(0f, 6f, (clampedValue - 0.5f) * 2f);

        instance.setParameterByName(paramName, dbValue);
    }

    // --- CONTROL DE EFECTOS (FX_Select) ---
    // effectIndex: 0 = None, 1 = Reverb, 2 = Delay, 3 = Distortion, 4 = LowPass, 5 = Flanger
    public void SetFXSelect(int channel, int effectIndex)
    {
        EfectoTemporal temporal = ObtenerEfectoTemporal(channel);
        if (temporal != null && temporal.Activo)
        {
            temporal.SeleccionManual = effectIndex;
            return;
        }

        FMOD.Studio.EventInstance instance = (channel == 1) ? songInstanceCh1 : songInstanceCh2;

        if (!instance.isValid())
        {
            Debug.Log($"[DJ_Manager DEBUG] SetFXSelect(ch={channel}, fx={effectIndex}) IGNORADO: la EventInstance del canal {channel} no es valida (no hay cancion cargada/sonando en ese canal en este momento).");
            return;
        }

        FMOD.RESULT result = instance.setParameterByName("FX_Select", effectIndex);
        Debug.Log($"[DJ_Manager DEBUG] SetFXSelect(ch={channel}, fx={effectIndex}) -> instance valida, FMOD.setParameterByName resultado: {result}");
    }

    // === TEMPORAL: helpers de prueba para QA manual, quitar despues de verificar ===
    [ContextMenu("TEST: Play Te gusto en Ch1")]
    private void DebugPlayTeGustoCh1() => PlaySong(1, 3);

    // --- INTENSIDAD PROGRESIVA DE FX (continua, proporcional a la altura de la mano) ---
    // Cada efecto tiene su PROPIO parametro continuo dedicado en FMOD (0-100), replicando
    // el patron de kinectv2: una sola fuente de automatizacion por propiedad, nunca dos
    // curvas mezcladas sobre el mismo Wet Mix. Por ahora solo "Reverb_Intensity" existe en
    // el proyecto FMOD (prueba de concepto en la cancion "Te gusto"); los demas se agregan
    // mas adelante replicando el mismo wiring en FMOD Studio para cada efecto/cancion.
    // effectIndex: 0 = None, 1 = Reverb, 2 = Delay, 3 = Distortion, 4 = LowPass, 5 = Flanger
    private static readonly string[] fxIntensityParams =
        { null, "Reverb_Intensity", "Delay_Intensity", "Distortion_Intensity", "LowPass_Intensity", "Flanger_Intensity" };

    /// <summary>
    /// Llamado cada frame por el lector de altura de mano (uno por canal). Pone el parametro
    /// de intensidad del efecto armado en value01*100, y fuerza a 0 el de todos los demas
    /// efectos de ese canal (mutua exclusion), para que nunca suene mas de un efecto a la vez
    /// y el efecto no armado quede completamente en seco (sin "fuga").
    /// </summary>
    public void SetFXIntensity(int channel, int armedEffectIndex, float value01)
    {
        FMOD.Studio.EventInstance instance = (channel == 1) ? songInstanceCh1 : songInstanceCh2;
        if (!instance.isValid()) return;

        float scaled = Mathf.Clamp01(value01) * 100f;
        EfectoTemporal temporal = ObtenerEfectoTemporal(channel);
        for (int i = 1; i < fxIntensityParams.Length; i++)
        {
            float intensidad = i == armedEffectIndex ? scaled : 0f;
            if (temporal != null && temporal.Activo)
                temporal.IntensidadManual[i] = intensidad;
            else
                instance.setParameterByName(fxIntensityParams[i], intensidad);
        }
    }

    private sealed class EfectoTemporal
    {
        internal FMOD.Studio.EventInstance Instancia;
        internal double Fin;
        internal float SeleccionManual;
        internal readonly float[] IntensidadManual = new float[fxIntensityParams.Length];
        internal int ParametrosDisponibles;
        internal bool Activo => Instancia.handle != System.IntPtr.Zero;
    }

    private readonly EfectoTemporal[] efectosPorPose = { new EfectoTemporal(), new EfectoTemporal() };

    private readonly EfectoPorPose[] efectosEnEsperaDeVinilo = new EfectoPorPose[2];

    internal void RecibirEfectoOficial(EfectoPorPose efecto)
    {
        if (DJPipelineEvaluator.Instance?.EsperaViniloProgramado(efecto.Canal) == true)
            efectosEnEsperaDeVinilo[efecto.Canal - 1] = efecto;
        else
            AplicarEfectoPorPose(efecto);
    }

    internal bool AplicarEfectoPorPose(EfectoPorPose efecto)
    {
        EfectoTemporal temporal = ObtenerEfectoTemporal(efecto.Canal);
        if (temporal == null || efecto.Tipo == EfectoPose.None) return false;

        FMOD.Studio.EventInstance instancia = GetSongInstance(efecto.Canal);
        if (!instancia.isValid()) return false;
        if (temporal.Activo && temporal.Instancia.handle != instancia.handle) RestaurarEfectoPorPose(temporal);

        if (!temporal.Activo)
        {
            if (instancia.getParameterByName("FX_Select", out temporal.SeleccionManual) != FMOD.RESULT.OK)
                return false;

            temporal.ParametrosDisponibles = 0;
            for (int i = 1; i < fxIntensityParams.Length; i++)
            {
                if (instancia.getParameterByName(fxIntensityParams[i], out temporal.IntensidadManual[i]) == FMOD.RESULT.OK)
                    temporal.ParametrosDisponibles |= 1 << i;
            }
        }

        int seleccion = (int)efecto.Tipo;
        if (instancia.setParameterByName("FX_Select", seleccion, true) != FMOD.RESULT.OK) return false;
        for (int i = 1; i < fxIntensityParams.Length; i++)
        {
            if ((temporal.ParametrosDisponibles & (1 << i)) != 0)
                instancia.setParameterByName(fxIntensityParams[i], i == seleccion ? 65f : 0f, true);
        }

        temporal.Instancia = instancia;
        temporal.Fin = Time.unscaledTimeAsDouble + efecto.DuracionMs / 1000d;
        return true;
    }

    internal void CancelarEfectosPorPose()
    {
        System.Array.Clear(efectosEnEsperaDeVinilo, 0, efectosEnEsperaDeVinilo.Length);
        foreach (EfectoTemporal temporal in efectosPorPose)
            RestaurarEfectoPorPose(temporal);
    }

    private void RevertirEfectosVencidos()
    {
        double ahora = Time.unscaledTimeAsDouble;
        foreach (EfectoTemporal temporal in efectosPorPose)
            if (temporal.Activo && ahora >= temporal.Fin) RestaurarEfectoPorPose(temporal);
    }

    private EfectoTemporal ObtenerEfectoTemporal(int canal) =>
        canal >= 1 && canal <= efectosPorPose.Length ? efectosPorPose[canal - 1] : null;

    private static void RestaurarEfectoPorPose(EfectoTemporal temporal)
    {
        if (!temporal.Activo) return;
        FMOD.Studio.EventInstance instancia = temporal.Instancia;
        temporal.Instancia = default;
        if (!instancia.isValid()) return;

        instancia.setParameterByName("FX_Select", temporal.SeleccionManual, true);
        for (int i = 1; i < fxIntensityParams.Length; i++)
        {
            if ((temporal.ParametrosDisponibles & (1 << i)) != 0)
                instancia.setParameterByName(fxIntensityParams[i], temporal.IntensidadManual[i], true);
        }
    }

    private void OnDisable() => CancelarEfectosPorPose();

    private void OnDestroy()
    {
        fixedPipelineClock = false;
        StopSong(1);
        StopSong(2);
    }

    /// <summary>
    /// Pobla automáticamente el array 'songEvents' desde la lista global de metadatos.
    /// </summary>
    public void AutoPopulateSongEventsFromMetadata(VinylMetadata[] metadatas)
    {
        if (metadatas == null || metadatas.Length == 0) return;

        songEvents = new FMODUnity.EventReference[metadatas.Length];
        for (int i = 0; i < metadatas.Length; i++)
        {
            if (metadatas[i] != null)
            {
                songEvents[i] = metadatas[i].fmodAudioEvent;
            }
        }
        Debug.Log($"[DJ_Manager] 'songEvents' poblado automáticamente con {songEvents.Length} eventos FMOD.");
    }

}