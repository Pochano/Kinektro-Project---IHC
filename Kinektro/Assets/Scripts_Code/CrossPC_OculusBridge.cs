using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Puente UDP del lado PC A (Oculus). Esta PC corre FMOD/DJ_Manager/FXSelector_Ch1/Ch2
/// (el audio real). Recibe de la PC del Kinect (PC B) los gestos ya procesados
/// (mano levantada/bajada, altura continua 0-1) y el efecto elegido por voz, y los
/// aplica directamente sobre los componentes locales. Tambien puede avisarle a la PC B
/// cuando hay una "ventana" abierta para elegir efectos y cuales estan disponibles.
///
/// No reemplaza el canal UDP local Kinect-middleware -> Unity (KinectUdpReceiver, puerto
/// 5005 en la PC del Kinect): este es un canal NUEVO y separado, entre las dos PCs.
///
/// Protocolo (texto UTF8, un mensaje por datagrama, campos separados por '|'):
///   PC B -> PC A (este script escucha):
///     HAND_RAISED|LEFT            HAND_RAISED|RIGHT
///     HAND_LOWERED|LEFT           HAND_LOWERED|RIGHT
///     HAND_HEIGHT|LEFT|0.73       HAND_HEIGHT|RIGHT|0.40   (continuo, cada frame)
///     SELECT_EFFECT|<canal>|<slot>                          (1=canal1/izq, 2=canal2/der; slot 1-5)
///   PC A -> PC B (este script envia, ver SendWindowOpen/SendWindowClose/SendFader):
///     WINDOW_OPEN|<canal>|<slot1,slot2,...>
///     WINDOW_CLOSE|<canal>
///     FADER|<canal>|<valor0a1>
///
///   Pipeline cooperativo (cada reto se identifica por partida y secuencia):
///     A -> B: PIPELINE_WINDOW_OPEN|partida, PIPELINE_HIT|partida|reto|control,
///             PIPELINE_WINDOW_CLOSE|partida|cantidadRetos|puntosDJ
///     B -> A: PIPELINE_OPEN_ACK|partida, PIPELINE_RESULT|partida|reto|resultado,
///             PIPELINE_COMPLETE|partida o PIPELINE_CANCELLED|partida
///     El resultado admite el sufijo opcional |efecto|canal|duracionMs sin cambiar el formato base.
///
///   PC B -> PC A, tutorial/calibracion (ver TutorialCalibracionJugadorB en la PC B):
///     JUGADOR_B_LISTO                 (el jugador B termino su tutorial de poses/calibracion y aprieto "JUGAR")
/// </summary>
public class CrossPC_OculusBridge : MonoBehaviour
{
    [Header("Red")]
    [Tooltip("Puerto local en el que esta PC (Oculus) escucha mensajes de la PC del Kinect.")]
    public int listenPort = 6005;
    [Tooltip("IP de la PC del Kinect (PC B) en la red local.")]
    public string remoteIP = "192.168.1.50";
    [Tooltip("Puerto en el que la PC del Kinect escucha (debe coincidir con listenPort de CrossPC_KinectBridge en esa PC).")]
    public int remotePort = 6006;
    [Tooltip("Cuantas veces se repite el envio de un mensaje discreto importante (WINDOW_OPEN/WINDOW_CLOSE/SELECT_EFFECT), para compensar la falta de confirmacion de UDP.")]
    public int redundantSends = 3;

    [Header("Referencias locales (misma escena, PC A)")]
    public FXSelector fxSelectorCh1;
    public FXSelector fxSelectorCh2;
    public DJ_Manager djManager;

    private UdpClient udpClient;
    private IPAddress pairedPeer;
    private bool peerReady;
    internal bool PeerReady => peerReady && Time.time - ultimoRecibidoTiempo < UMBRAL_DESCONEXION;
    private Thread receiveThread;
    private volatile bool running = false;

    private readonly Queue<string> inboundQueue = new Queue<string>();
    private readonly object queueLock = new object();

    private const float PipelineRetrySeconds = 1f;
    private const float PipelineOpenTimeoutSeconds = 5f;
    private readonly Dictionary<int, string> pendingPoseMessages = new Dictionary<int, string>();
    private readonly Dictionary<int, ConfiguracionLuces> lucesPorPose = new Dictionary<int, ConfiguracionLuces>();
    private readonly Dictionary<int, PasoKinectPipeline> pasosOficiales = new Dictionary<int, PasoKinectPipeline>();
    private long pipelineSession;
    private long lastPipelineSession;
    private int lastPoseId;
    private string pipelineCloseMessage;
    private bool pipelineOpenAcknowledged;
    private bool pipelineComplete;
    private float nextPipelineRetry;
    private float pipelineCloseStarted;
    public int PosesAssigned { get; private set; }
    public int PosesDone { get; private set; }
    internal event Action<ConfiguracionLuces> PoseAcertada;
    internal event Action<ConfiguracionLuces> LuzOficialAcertada;
    public bool IsWaitingForPipelineResults => pipelineCloseMessage != null;
    public bool PipelineResultsIncomplete { get; private set; }


    // Estado de conexion (para el indicador de la esquina superior derecha, siempre visible)
    private Text textoConexion;
    private bool huboRecibido = false;
    private float ultimoRecibidoTiempo = 0f;
    private string ultimoRecibidoMsg = "";
    private bool huboEnviado = false;
    private float ultimoEnviadoTiempo = 0f;
    private string ultimoEnviadoMsg = "";

    // Deteccion de desconexion: mandamos un PING propio cada INTERVALO_PING segundos (haya
    // o no otra actividad) para tener siempre trafico con que medir si la otra PC sigue ahi.
    // Si pasan mas de UMBRAL_DESCONEXION segundos sin recibir NADA (ni PING ni ningun otro
    // mensaje), asumimos que la otra PC se desconecto.
    private const float INTERVALO_PING = 1f;
    private const float UMBRAL_DESCONEXION = 4f;
    private float proximoPingTiempo = 0f;
    private Text textoAlertaDesconexion;
    private bool conectadoPrevio = true;

    // Aviso de "Jugador B listo" (tutorial/calibracion terminado del lado de la PC B).
    // No es un estado de conexion, por eso es un banner aparte: se prende un ratito
    // cuando llega el mensaje y se apaga solo.
    public bool JugadorBListo { get; private set; } = false;
    private Text textoAvisoListo;
    private Coroutine avisoListoCoroutine;
    private const float SEGUNDOS_AVISO_LISTO = 5f;

    internal KinektroGameScene RoundFlow { get; set; }

    internal void SendRoundMessage(string message) => SendOnce(message);
    internal void ResetPlayerReadiness()
    {
        peerReady = false;
        JugadorBListo = false;
    }

    private bool IsCurrentCalibration(string[] parts) =>
        RoundFlow == null || (parts.Length == 2 && long.TryParse(parts[1], out long round) &&
            round == RoundFlow.ReadinessRound);

    void Start()
    {
        if (KinektroSession.Role == KinektroRole.GameVr)
        {
            pairedPeer = KinektroSession.Peer;
            if (pairedPeer != null) remoteIP = pairedPeer.ToString();
        }

        udpClient = new UdpClient(listenPort);
        running = true;
        receiveThread = new Thread(ReceiveLoop);
        receiveThread.IsBackground = true;
        receiveThread.Start();

        ConstruirUIConexion();

        Debug.Log($"[CrossPC_OculusBridge] Escuchando a la PC del Kinect en el puerto UDP {listenPort}. Enviando a {remoteIP}:{remotePort}.");
    }

    // Mismo indicador que en CrossPC_KinectBridge (PC B), visto desde el lado de la PC A:
    // confirma a simple vista que los datos realmente estan viajando en ambos sentidos.
    private Font ObtenerFuenteUI()
    {
        Font f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (f == null) f = Resources.GetBuiltinResource<Font>("Arial.ttf");
        return f;
    }

    private void ConstruirUIConexion()
    {
        var canvasGO = new GameObject("ConexionStatus_Canvas");
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 1000;
        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);

        var go = new GameObject("TextoConexion", typeof(RectTransform));
        go.transform.SetParent(canvasGO.transform, false);
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(1f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(1f, 1f);
        rt.anchoredPosition = new Vector2(-20f, -20f);
        rt.sizeDelta = new Vector2(680f, 110f);

        textoConexion = go.AddComponent<Text>();
        textoConexion.font = ObtenerFuenteUI();
        textoConexion.fontSize = 20;
        textoConexion.fontStyle = FontStyle.Bold;
        textoConexion.alignment = TextAnchor.UpperRight;
        textoConexion.color = Color.white;
        textoConexion.text = "PC B -> A: sin datos aun\nA -> PC B: sin datos aun";

        // Banner grande de alerta (oculto hasta que se detecte una desconexion real).
        var alertaGO = new GameObject("TextoAlertaDesconexion", typeof(RectTransform));
        alertaGO.transform.SetParent(canvasGO.transform, false);
        var alertaRT = alertaGO.GetComponent<RectTransform>();
        alertaRT.anchorMin = new Vector2(0.5f, 1f);
        alertaRT.anchorMax = new Vector2(0.5f, 1f);
        alertaRT.pivot = new Vector2(0.5f, 1f);
        alertaRT.anchoredPosition = new Vector2(0f, -20f);
        alertaRT.sizeDelta = new Vector2(1400f, 90f);

        textoAlertaDesconexion = alertaGO.AddComponent<Text>();
        textoAlertaDesconexion.font = ObtenerFuenteUI();
        textoAlertaDesconexion.fontSize = 42;
        textoAlertaDesconexion.fontStyle = FontStyle.Bold;
        textoAlertaDesconexion.alignment = TextAnchor.UpperCenter;
        textoAlertaDesconexion.color = new Color(1f, 0.3f, 0.3f);
        textoAlertaDesconexion.text = "¡ALERTA! JUGADOR B DESCONECTADO - Esperando a que se reconecte...";
        alertaGO.SetActive(false);

        // Banner positivo (verde), debajo del de desconexion: avisa cuando el Jugador B
        // termina su tutorial/calibracion y esta listo para arrancar.
        var avisoGO = new GameObject("TextoAvisoJugadorBListo", typeof(RectTransform));
        avisoGO.transform.SetParent(canvasGO.transform, false);
        var avisoRT = avisoGO.GetComponent<RectTransform>();
        avisoRT.anchorMin = new Vector2(0.5f, 1f);
        avisoRT.anchorMax = new Vector2(0.5f, 1f);
        avisoRT.pivot = new Vector2(0.5f, 1f);
        avisoRT.anchoredPosition = new Vector2(0f, -120f);
        avisoRT.sizeDelta = new Vector2(1400f, 90f);

        textoAvisoListo = avisoGO.AddComponent<Text>();
        textoAvisoListo.font = ObtenerFuenteUI();
        textoAvisoListo.fontSize = 42;
        textoAvisoListo.fontStyle = FontStyle.Bold;
        textoAvisoListo.alignment = TextAnchor.UpperCenter;
        textoAvisoListo.color = new Color(0.3f, 1f, 0.45f);
        textoAvisoListo.text = "¡JUGADOR B LISTO! Ya termino su tutorial de calibracion.";
        avisoGO.SetActive(false);
    }

    private void ActualizarTextoConexion()
    {
        if (textoConexion == null) return;

        string recibido = huboRecibido
            ? $"{ultimoRecibidoMsg} (hace {(Time.time - ultimoRecibidoTiempo):F1}s)"
            : "sin datos aun";
        string enviado = huboEnviado
            ? $"{ultimoEnviadoMsg} (hace {(Time.time - ultimoEnviadoTiempo):F1}s)"
            : "sin datos aun";

        bool recibidoOk = huboRecibido && (Time.time - ultimoRecibidoTiempo) < 5f;
        bool enviadoOk = huboEnviado && (Time.time - ultimoEnviadoTiempo) < 5f;

        textoConexion.text = $"PC B -> A: {recibido}\nA -> PC B: {enviado}";
        textoConexion.color = (recibidoOk && enviadoOk) ? new Color(0.4f, 1f, 0.5f) : new Color(1f, 0.75f, 0.3f);
    }

    // Se llama todos los frames: prende/apaga el banner de alerta segun si hace mas de
    // UMBRAL_DESCONEXION segundos que no llega nada de la PC B, y corta el pipeline en
    // curso justo en el momento en que se detecta la desconexion (no en cada frame despues).
    private void ActualizarAlertaDesconexion()
    {
        if (textoAlertaDesconexion == null) return;

        // Si nunca recibimos nada todavia no mostramos alerta: no sabemos si esta
        // desconectado o simplemente todavia no empezo a mandar datos.
        if (!huboRecibido)
        {
            textoAlertaDesconexion.gameObject.SetActive(false);
            return;
        }

        bool conectadoAhora = (Time.time - ultimoRecibidoTiempo) < UMBRAL_DESCONEXION;
        textoAlertaDesconexion.gameObject.SetActive(!conectadoAhora);

        if (conectadoPrevio && !conectadoAhora)
        {
            peerReady = false;
            if (DJPipelineEvaluator.Instance != null) DJPipelineEvaluator.Instance.AbortarPipeline();
        }

        conectadoPrevio = conectadoAhora;
    }

    private void ReceiveLoop()
    {
        IPEndPoint anyIP = new IPEndPoint(IPAddress.Any, 0);

        while (running)
        {
            try
            {
                byte[] data = udpClient.Receive(ref anyIP);
                if (pairedPeer != null && !pairedPeer.Equals(anyIP.Address)) continue;
                string message = Encoding.UTF8.GetString(data);

                lock (queueLock)
                {
                    inboundQueue.Enqueue(message);
                }
            }
            catch (Exception)
            {
                // el socket se cerro o hubo un error de red; salimos silenciosamente
            }
        }
    }

    void Update()
    {
        List<string> toProcess = null;

        lock (queueLock)
        {
            if (inboundQueue.Count > 0)
            {
                toProcess = new List<string>(inboundQueue);
                inboundQueue.Clear();
            }
        }

        if (toProcess != null)
        {
            foreach (string message in toProcess)
            {
                HandleMessage(message);
            }
        }

        ActualizarTextoConexion();
        ActualizarAlertaDesconexion();
        RetryPipelineMessages();

        if (Time.time >= proximoPingTiempo)
        {
            SendOnce("PING");
            RoundFlow?.RepeatRoundMessages();
            proximoPingTiempo = Time.time + INTERVALO_PING;
        }
    }

    private void HandleMessage(string message)
    {
        string[] parts = message.Split('|');
        if (parts.Length == 0) return;

        huboRecibido = true;
        ultimoRecibidoTiempo = Time.time;
        ultimoRecibidoMsg = parts[0];

        bool acceptsPerformanceInput = RoundFlow == null || (pipelineSession != 0 && !IsWaitingForPipelineResults);
        switch (parts[0])
        {
            case "PING":
                if (pairedPeer != null && IsCurrentCalibration(parts)) peerReady = false;
                break; // solo sirve para confirmar que la PC B sigue conectada

            case "PLAYER_READY":
                if (IsCurrentCalibration(parts))
                {
                    peerReady = true;
                    if (!JugadorBListo) HandleJugadorBListo();
                }
                break;

            case "REMATCH_VOTE":
            case "REMATCH_ACK":
            case "SESSION_LEAVE":
                RoundFlow?.HandleRoundMessage(parts);
                break;

            case "PIPELINE_OPEN_ACK":
                if (IsCurrentPipeline(parts))
                    pipelineOpenAcknowledged = true;
                break;

            case "PIPELINE_RESULT":
                if ((parts.Length == 4 || parts.Length == 7 || parts.Length == 8) && IsCurrentPipeline(parts) &&
                    int.TryParse(parts[2], out int poseId) && int.TryParse(parts[3], out int result))
                    HandlePipelineResult(poseId, result, EfectoPorPose.Leer(parts), parts.Length == 8 ? parts[7] : null);
                break;

            case "PIPELINE_COMPLETE":
                if (IsCurrentPipeline(parts) && IsWaitingForPipelineResults)
                {
                    pipelineComplete = true;
                    TryCompletePipeline();
                }
                break;

            case "PIPELINE_CANCELLED":
                if (IsCurrentPipeline(parts))
                    DJPipelineEvaluator.Instance?.AbortarPipeline();
                break;

            case "HAND_RAISED":
                if (acceptsPerformanceInput && parts.Length >= 2) HandleHandRaised(parts[1]);
                break;

            case "HAND_LOWERED":
                if (acceptsPerformanceInput && parts.Length >= 2) HandleHandLowered(parts[1]);
                break;

            case "HAND_HEIGHT":
                if (acceptsPerformanceInput && parts.Length >= 3) HandleHandHeight(parts[1], parts[2]);
                break;

            case "SELECT_EFFECT":
                if (acceptsPerformanceInput && parts.Length >= 3) HandleSelectEffect(parts[1], parts[2]);
                break;

            case "JUGADOR_B_LISTO":
                HandleJugadorBListo();
                break;

            default:
                Debug.LogWarning($"[CrossPC_OculusBridge] Mensaje no reconocido: {message}");
                break;
        }
    }

    private void HandleHandRaised(string side)
    {
        Debug.Log($"[CrossPC_OculusBridge] RX: HAND_RAISED|{side}");
        if (side == "LEFT" && fxSelectorCh1 != null) fxSelectorCh1.ActivateSelected();
        else if (side == "RIGHT" && fxSelectorCh2 != null) fxSelectorCh2.ActivateSelected();
    }

    private void HandleHandLowered(string side)
    {
        Debug.Log($"[CrossPC_OculusBridge] RX: HAND_LOWERED|{side}");
        if (side == "LEFT" && fxSelectorCh1 != null) fxSelectorCh1.Deactivate();
        else if (side == "RIGHT" && fxSelectorCh2 != null) fxSelectorCh2.Deactivate();
    }

    private void HandleHandHeight(string side, string valueStr)
    {
        if (djManager == null) return;
        if (!float.TryParse(valueStr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float value01)) return;

        value01 = Mathf.Clamp01(value01);

        if (side == "LEFT" && fxSelectorCh1 != null)
        {
            djManager.SetFXIntensity(1, fxSelectorCh1.ArmedEffect, value01);
        }
        else if (side == "RIGHT" && fxSelectorCh2 != null)
        {
            djManager.SetFXIntensity(2, fxSelectorCh2.ArmedEffect, value01);
        }
    }

    private void HandleSelectEffect(string channelStr, string slotStr)
    {
        if (!int.TryParse(channelStr, out int channel)) return;
        if (!int.TryParse(slotStr, out int slot)) return;

        if (channel == 1 && fxSelectorCh1 != null) fxSelectorCh1.SelectEffect(slot);
        else if (channel == 2 && fxSelectorCh2 != null) fxSelectorCh2.SelectEffect(slot);

        Debug.Log($"[CrossPC_OculusBridge] Efecto seleccionado por voz desde PC B: canal={channel} slot={slot}");
    }

    // Aviso de que B confirmo la calibracion de esta ronda.
    private void HandleJugadorBListo()
    {
        JugadorBListo = true;
        Debug.Log("<color=green>[CrossPC_OculusBridge] El Jugador B termino el tutorial y esta LISTO para jugar.</color>");

        if (textoAvisoListo == null) return;
        if (avisoListoCoroutine != null) StopCoroutine(avisoListoCoroutine);
        avisoListoCoroutine = StartCoroutine(MostrarAvisoListoRoutine());
    }

    private IEnumerator MostrarAvisoListoRoutine()
    {
        textoAvisoListo.gameObject.SetActive(true);
        yield return new WaitForSeconds(SEGUNDOS_AVISO_LISTO);
        textoAvisoListo.gameObject.SetActive(false);
        avisoListoCoroutine = null;
    }

    // --- Envio hacia la PC del Kinect (llamar desde el flujo del DJ en PC A) ---

    /// <summary>Avisa a la PC B que se abrio una ventana para elegir efectos en este canal, y cuales estan disponibles (1=Reverb,2=Delay,3=Distortion,4=LowPass,5=Flanger).</summary>
    public void SendWindowOpen(int channel, int[] availableSlots)
    {
        string slotsCsv = string.Join(",", availableSlots);
        SendReliable($"WINDOW_OPEN|{channel}|{slotsCsv}");
    }

    public void SendWindowClose(int channel)
    {
        SendReliable($"WINDOW_CLOSE|{channel}");
    }

    /// <summary>Envio continuo opcional (sin redundancia) de un valor de fader/knob a la PC B, por si su pantalla lo quiere reflejar.</summary>
    public void SendFader(int channel, float value01)
    {
        SendOnce($"FADER|{channel}|{Mathf.Clamp01(value01).ToString(System.Globalization.CultureInfo.InvariantCulture)}");
    }

    public void StartPipelineSession()
    {
        ResetPipelineTransport();
        djManager?.CancelarEfectosPorPose();
        PosesAssigned = 0;
        PosesDone = 0;
        PipelineResultsIncomplete = false;
        if (!isActiveAndEnabled) return;

        pipelineSession = Math.Max(DateTime.UtcNow.Ticks, lastPipelineSession + 1);
        lastPipelineSession = pipelineSession;
        nextPipelineRetry = Time.unscaledTime + PipelineRetrySeconds;
        SendReliable($"PIPELINE_WINDOW_OPEN|{pipelineSession}");
    }

    public void SendPipelineHit(DJControlTarget control, ConfiguracionLuces luces = null)
    {
        if (pipelineSession == 0 || IsWaitingForPipelineResults) return;

        int poseId = ++lastPoseId;
        string message = $"PIPELINE_HIT|{pipelineSession}|{poseId}|{control}";
        pendingPoseMessages.Add(poseId, message);
        if (luces != null) lucesPorPose.Add(poseId, luces);
        SendReliable(message);
    }

    internal void EnviarPasosOficiales(List<PasoKinectPipeline> pasos)
    {
        if (pipelineSession == 0 || IsWaitingForPipelineResults || pasos == null) return;
        foreach (PasoKinectPipeline paso in pasos)
        {
            int id = ++lastPoseId;
            string mensaje = paso.CrearMensaje(pipelineSession, id);
            pasosOficiales.Add(id, paso);
            pendingPoseMessages.Add(id, mensaje);
            SendReliable(mensaje);
        }
    }

    public void FinishPipelineSession(int djScore)
    {
        if (pipelineSession == 0) return;

        pipelineCloseStarted = Time.unscaledTime;
        pipelineCloseMessage = $"PIPELINE_WINDOW_CLOSE|{pipelineSession}|{lastPoseId}|{djScore}";
        SendReliable(pipelineCloseMessage);
    }

    public void CancelPipelineSession()
    {
        PipelineResultsIncomplete = IsWaitingForPipelineResults;
        ResetPipelineTransport();
        djManager?.CancelarEfectosPorPose();
    }

    private bool IsCurrentPipeline(string[] parts) =>
        pipelineSession != 0 && parts.Length >= 2 && long.TryParse(parts[1], out long session) &&
        session == pipelineSession;

    private void HandlePipelineResult(int poseId, int result, EfectoPorPose efecto, string luzDevuelta)
    {
        if (result < -1 || result > 1 || !pendingPoseMessages.Remove(poseId)) return;

        lucesPorPose.Remove(poseId, out ConfiguracionLuces luces);
        pasosOficiales.Remove(poseId, out PasoKinectPipeline paso);
        pipelineOpenAcknowledged = true;
        if (result >= 0) PosesAssigned++;
        if (result == 0) SonidosPartida.ReproducirFalla();
        if (result == 1)
        {
            PosesDone++;
            if (paso == null)
            {
                PoseAcertada?.Invoke(luces);
                if (efecto.Tipo != EfectoPose.None) djManager?.AplicarEfectoPorPose(efecto);
            }
            else
            {
                if (paso.luzAlAcertar != null && luzDevuelta == paso.luzAlAcertar.clave)
                    LuzOficialAcertada?.Invoke(paso.luzAlAcertar);
                if (efecto.Tipo != EfectoPose.None && efecto.Tipo == paso.efectoAlAcertar &&
                    efecto.Canal == paso.canalEfecto && efecto.DuracionMs == Mathf.RoundToInt(paso.duracionEfecto * 1000f))
                    djManager?.RecibirEfectoOficial(efecto);
            }
        }

        if (!TryCompletePipeline())
            DJPipelineEvaluator.Instance?.ActualizarScoreComboUI();
    }

    private bool TryCompletePipeline()
    {
        if (!pipelineComplete || pendingPoseMessages.Count != 0) return false;

        RoundFlow?.ShowRoundResult(pipelineSession);
        ResetPipelineTransport();
        DJPipelineEvaluator.Instance?.ActualizarScoreComboUI();
        return true;
    }

    private void RetryPipelineMessages()
    {
        if (pipelineSession == 0 || Time.unscaledTime < nextPipelineRetry) return;

        if (IsWaitingForPipelineResults && !pipelineOpenAcknowledged &&
            Time.unscaledTime - pipelineCloseStarted >= PipelineOpenTimeoutSeconds)
        {
            CancelPipelineSession();
            DJPipelineEvaluator.Instance?.ActualizarScoreComboUI();
            return;
        }

        nextPipelineRetry = Time.unscaledTime + PipelineRetrySeconds;
        if (!pipelineOpenAcknowledged)
            SendOnce($"PIPELINE_WINDOW_OPEN|{pipelineSession}");

        foreach (string message in pendingPoseMessages.Values)
            SendOnce(message);

        if (IsWaitingForPipelineResults && !pipelineComplete)
            SendOnce(pipelineCloseMessage);
    }

    private void ResetPipelineTransport()
    {
        pipelineSession = 0;
        lastPoseId = 0;
        pipelineOpenAcknowledged = false;
        pipelineComplete = false;
        pipelineCloseMessage = null;
        pendingPoseMessages.Clear();
        lucesPorPose.Clear();
        pasosOficiales.Clear();
    }

    private void SendReliable(string message)
    {
        Debug.Log($"[CrossPC_OculusBridge] Enviando (x{Mathf.Max(1, redundantSends)}): {message}");
        for (int i = 0; i < Mathf.Max(1, redundantSends); i++)
        {
            SendOnce(message);
        }
    }

    private void SendOnce(string message)
    {
        if (udpClient == null) return;

        try
        {
            byte[] data = Encoding.UTF8.GetBytes(message);
            udpClient.Send(data, data.Length, remoteIP, remotePort);

            huboEnviado = true;
            ultimoEnviadoTiempo = Time.time;
            ultimoEnviadoMsg = message.Split('|')[0];
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[CrossPC_OculusBridge] No se pudo enviar '{message}' a {remoteIP}:{remotePort}: {e.Message}");
        }
    }

    void OnDestroy()
    {
        running = false;
        udpClient?.Close();

        if (receiveThread != null && receiveThread.IsAlive)
        {
            receiveThread.Join(500);
        }
    }
}
