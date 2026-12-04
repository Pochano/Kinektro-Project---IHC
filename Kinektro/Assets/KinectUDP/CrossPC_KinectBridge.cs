using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.InputSystem;

/// <summary>
/// Puente UDP del lado PC B (Kinect). Esta PC NO tiene DJ_Manager/FMOD: solo tiene el
/// Kinect (via KinectUdpReceiver, canal LOCAL existente en el puerto 5005) y el
/// GestureDetector ya calculando gestos sobre esos datos. Este script reenvia esos
/// gestos (mano levantada/bajada + altura continua) a la PC A (Oculus), y expone el
/// metodo SelectEffectByVoice para que un reconocedor de voz (ver VoiceEffectSelector.cs)
/// le diga a la PC A que efecto armar en cada canal.
///
/// Cableado en el Inspector de esta escena (PC B):
///   GestureDetector.onLeftHandRaised    -> este componente . OnLeftHandRaised()
///   GestureDetector.onLeftHandLowered   -> este componente . OnLeftHandLowered()
///   GestureDetector.onRightHandRaised   -> este componente . OnRightHandRaised()
///   GestureDetector.onRightHandLowered  -> este componente . OnRightHandLowered()
///   GestureDetector.onLeftHandHeightChanged  -> este componente . OnLeftHandHeightChanged(float)
///   GestureDetector.onRightHandHeightChanged -> este componente . OnRightHandHeightChanged(float)
///
/// En esta escena, el GestureDetector puede dejar djManager/fxSelectorCh1/fxSelectorCh2/meterCh1/
/// meterCh2 SIN asignar (null): el patch en GestureDetector.cs hace que las alturas se sigan
/// calculando y emitiendo igual, sin esos componentes locales que solo existen en PC A.
///
/// Protocolo: ver comentario en CrossPC_OculusBridge.cs (es el mismo, visto desde el otro lado).
/// </summary>
public class CrossPC_KinectBridge : MonoBehaviour
{
    [Header("Red")]
    [Tooltip("Puerto local en el que esta PC (Kinect) escucha mensajes de la PC del Oculus.")]
    public int listenPort = 6006;
    [Tooltip("IP de la PC del Oculus (PC A) en la red local.")]
    public string remoteIP = "192.168.1.40";
    [Tooltip("Puerto en el que la PC del Oculus escucha (debe coincidir con listenPort de CrossPC_OculusBridge en esa PC).")]
    public int remotePort = 6005;
    [Tooltip("Cuantas veces se repite el envio de un mensaje discreto importante (SELECT_EFFECT), para compensar la falta de confirmacion de UDP.")]
    public int redundantSends = 3;

    [Header("Comportamiento")]
    [Tooltip("Si esta activo, SelectEffectByVoice ignora (solo loguea advertencia) una seleccion de voz si la PC A no abrio ventana para ese canal. Si esta desactivado, siempre se envia.")]
    public bool requireWindowOpenForVoiceSelection = false;

    [Header("Prompts de pose para el Pipeline (Jugador B)")]
    [Tooltip("PoseIdentifier de esta escena, para saber en vivo que pose esta haciendo el jugador B. Si se deja vacio, se busca automaticamente con FindObjectOfType al recibir el primer PIPELINE_HIT.")]
    public PoseIdentifier poseIdentifier;
    [Tooltip("Cuantos segundos tiene el jugador B para lograr la pose pedida antes de marcarse como FALLASTE. Se bajo de 3s a 2s para que el pipeline se sienta mas rapido/dinamico (tipo Just Dance) ahora que hay mas variedad de poses.")]
    public float segundosParaHacerGesto = 2f;

    // Que pose le mostramos al jugador B segun que control toco el jugador A. Editable
    // desde el Inspector - cambia esto si tus poses grabadas tienen otros nombres, o si
    // querés repartir los controles entre las poses de otra forma.
    [System.Serializable]
    public struct MapeoControlPose
    {
        public DJControlTarget control;
        public string nombrePose;
    }

    [Tooltip("Mapeo de que pose debe hacer el jugador B segun el control que acerto el jugador A. Los nombres de pose tienen que coincidir EXACTO con los nombres guardados en PoseMapperUI.")]
    public List<MapeoControlPose> mapeoControlAPose = new List<MapeoControlPose>
    {
        // Los primeros 3 son los que de verdad usa Pipeline_Prueba1.asset (el chart de
        // prueba ya existente) - se dejan igual que antes para no romper esa demo.
        // El resto cubre TODOS los controles del enum (canal 1, canal 2 y crossfader),
        // repartiendo las 10 poses que ya tenes grabadas (las 4 originales + las 6
        // nuevas) en rotacion, para que el pipeline completo use variedad de gestos en
        // vez de repetir siempre las mismas 3.
        new MapeoControlPose { control = DJControlTarget.VolFader_Ch1,     nombrePose = "BrazosArriba" },
        new MapeoControlPose { control = DJControlTarget.EqLow_Ch1,        nombrePose = "DerechaArriba" },
        new MapeoControlPose { control = DJControlTarget.PlayButton_Ch1,   nombrePose = "IzquierdaArriba" },

        new MapeoControlPose { control = DJControlTarget.Gain_Ch1,        nombrePose = "neutro" },
        new MapeoControlPose { control = DJControlTarget.EqMid_Ch1,       nombrePose = "RodillaDerechaArriba" },
        new MapeoControlPose { control = DJControlTarget.EqHigh_Ch1,      nombrePose = "RodillaIzquierdaArriba" },
        new MapeoControlPose { control = DJControlTarget.CueButton_Ch1,   nombrePose = "BrazosArribaDerecha" },
        new MapeoControlPose { control = DJControlTarget.LoopToggle_Ch1,  nombrePose = "BrazosArribaIzquierda" },
        new MapeoControlPose { control = DJControlTarget.TempoFader_Ch1,  nombrePose = "BrazoRodillaDerecha" },
        new MapeoControlPose { control = DJControlTarget.ResetTempo_Ch1,  nombrePose = "BrazoRodillaIzquierda" },
        new MapeoControlPose { control = DJControlTarget.LoadVinyl_Ch1,   nombrePose = "BrazosArriba" },

        new MapeoControlPose { control = DJControlTarget.VolFader_Ch2,    nombrePose = "DerechaArriba" },
        new MapeoControlPose { control = DJControlTarget.TempoFader_Ch2,  nombrePose = "IzquierdaArriba" },
        new MapeoControlPose { control = DJControlTarget.Gain_Ch2,        nombrePose = "neutro" },
        new MapeoControlPose { control = DJControlTarget.EqLow_Ch2,       nombrePose = "RodillaDerechaArriba" },
        new MapeoControlPose { control = DJControlTarget.EqMid_Ch2,       nombrePose = "RodillaIzquierdaArriba" },
        new MapeoControlPose { control = DJControlTarget.EqHigh_Ch2,      nombrePose = "BrazosArribaDerecha" },
        new MapeoControlPose { control = DJControlTarget.PlayButton_Ch2,  nombrePose = "BrazosArribaIzquierda" },
        new MapeoControlPose { control = DJControlTarget.CueButton_Ch2,   nombrePose = "BrazoRodillaDerecha" },
        new MapeoControlPose { control = DJControlTarget.LoopToggle_Ch2,  nombrePose = "BrazoRodillaIzquierda" },
        new MapeoControlPose { control = DJControlTarget.ResetTempo_Ch2,  nombrePose = "BrazosArriba" },
        new MapeoControlPose { control = DJControlTarget.LoadVinyl_Ch2,   nombrePose = "DerechaArriba" },

        new MapeoControlPose { control = DJControlTarget.Crossfader,      nombrePose = "IzquierdaArriba" },
    };

    [Header("Baile libre (Jugador B) entre aciertos")]
    [Tooltip("Si esta activo, mientras el pipeline esta corriendo y no hay un gesto pedido, el icono sigue animado en loop cambiando de pose cada tantos segundos, para que el Jugador B no se quede parado esperando el proximo acierto - como si estuviera bailando libre al ritmo de la cancion.")]
    public bool permitirBaileLibre = true;
    [Tooltip("Cada cuantos segundos cambia de pose el baile libre.")]
    public float segundosPorPoseBaileLibre = 2.5f;
    [Tooltip("Poses que se usan para el baile libre, en el orden que se listen. Si se deja vacio, se usan automaticamente todas las poses distintas que ya aparecen en mapeoControlAPose.")]
    public List<string> posesBaileLibre = new List<string>();

    private GameObject canvasPromptGO;
    private bool playerCalibrated;
    private Text textoEstado;
    private Text promptPoseText;
    private Text promptResultadoText;
    private Coroutine promptCoroutineActual;

    // Esqueleto en vivo, chico, abajo a la izquierda de la pantalla de juego: para que
    // el jugador vea en todo momento los movimientos que esta haciendo (no solo cuando
    // acierta o falla una pose). Usa la misma fuente de datos que PoseIdentifier.
    private SkeletonOverlay2D esqueletoMini;

    private readonly Dictionary<int, (PasoKinectRecibido Paso, float Llegada)> pendingPoses =
        new Dictionary<int, (PasoKinectRecibido, float)>();
    private readonly Dictionary<int, string> poseResults = new Dictionary<int, string>();
    private float ultimoResultadoPose;
    private long pipelineSession;
    private int nextPoseId;
    private int finalPoseId = -1;
    private int finalDjScore;
    private int posesAssigned;
    private int posesDone;
    private bool pipelineFinished;
    private bool pipelineCancelled;
    private string previousRequestedPose;
    private Vector2 poseIconPosition;
    private const float PoseFeedbackSeconds = 0.4f;
    private bool PipelineActive => pipelineSession != 0 && !pipelineFinished && !pipelineCancelled;

    // --- Pantalla "a lo Just Dance": icono grande de la pose + fondo animado y colorido ---
    private Image iconoGestoActual;
    private Coroutine animacionIconoActual;
    private ConfettiEffectUI confetti;
    private readonly Dictionary<string, Sprite> cacheSpritesPose = new Dictionary<string, Sprite>();
    private readonly Dictionary<string, Sprite[]> cacheCuadrosPose = new Dictionary<string, Sprite[]>();
    private SpriteLoopAnimator animadorIcono;
    private Coroutine baileLibreCoroutine;
    private Coroutine feedbackPoseLibreCoroutine;
    private bool pipelineVentanaAbierta = false;

    // Las poses "libres" (bailadas durante el baile libre, fuera del pipeline) tambien
    // suman puntos, pero bastante menos que un paso real del pipeline - son un bonus
    // oportunista, no el objetivo principal.
    private const int PuntosPorPoseLibre = DJPipelineRules.PointsPerPose / 4;
    private int posesLibresDone;
    private Text textoScoreLive;

    // Nombre lindo para mostrar en pantalla segun el nombre interno de la pose (el que
    // esta grabado en PoseMapperUI/poses.json). Si una pose nueva no esta en esta lista,
    // se muestra su nombre tal cual en mayusculas.
    private static readonly Dictionary<string, string> NombresAmigablesPose = new Dictionary<string, string>
    {
        { "BrazosArriba", "¡BRAZOS ARRIBA!" },
        { "DerechaArriba", "¡BRAZO DERECHO ARRIBA!" },
        { "IzquierdaArriba", "¡BRAZO IZQUIERDO ARRIBA!" },
        { "neutro", "POSICIÓN NEUTRA" },
        { "RodillaDerechaArriba", "¡RODILLA DERECHA ARRIBA!" },
        { "RodillaIzquierdaArriba", "¡RODILLA IZQUIERDA ARRIBA!" },
        { "BrazosArribaDerecha", "¡BRAZOS ARRIBA, A LA DERECHA!" },
        { "BrazosArribaIzquierda", "¡BRAZOS ARRIBA, A LA IZQUIERDA!" },
        { "BrazoRodillaDerecha", "¡RODILLA Y BRAZO, A LA DERECHA!" },
        { "BrazoRodillaIzquierda", "¡RODILLA Y BRAZO, A LA IZQUIERDA!" },
    };

    [Header("Modo de Prueba (sin necesidad de PC A / musica)")]
    [Tooltip("Si esta activo, podes apretar la tecla de abajo para simular una corrida completa del pipeline (varios gestos pedidos en secuencia), sin que la PC A este corriendo ni haya tocado Play. Sirve para probar solo la pantalla del Jugador B: iconos, animaciones, confeti, etc. El reconocimiento de pose sigue siendo el real (necesitas el Kinect funcionando igual).")]
    public bool permitirModoPrueba = true;
    [Tooltip("Tecla que arranca la simulacion de pipeline de prueba.")]
    public Key teclaSimularPipeline = Key.P;
    [Tooltip("Cuantos gestos pide la simulacion de prueba, uno despues del otro. Con las 10 poses grabadas, 10 hace que la prueba pase una vez por cada una (pipeline completo); un multiplo de 10 repite el ciclo.")]
    public int cantidadGestosSimulados = 10;
    [Tooltip("Pausa extra entre que termina de resolverse un gesto simulado y arranca el siguiente, en segundos. Se bajo de 0.5s a 0.2s para que la secuencia se sienta mas rapida y dinamica.")]
    public float pausaEntreGestosSimulados = 0.2f;

    private Coroutine simulacionPruebaActual;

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
    private Text textoPoseDetectada;
    private bool conectadoPrevio = true;

    private UdpClient udpClient;
    private IPAddress pairedPeer;
    private Thread receiveThread;
    private volatile bool running = false;

    private readonly Queue<string> inboundQueue = new Queue<string>();
    private readonly object queueLock = new object();

    // Estado de "ventana abierta" reportado por la PC A, por canal.
    private readonly Dictionary<int, bool> windowOpenByChannel = new Dictionary<int, bool>();
    private readonly Dictionary<int, HashSet<int>> availableEffectsByChannel = new Dictionary<int, HashSet<int>>();
    private readonly Dictionary<int, float> lastFaderByChannel = new Dictionary<int, float>();

    internal KinektroGameScene RoundFlow { get; set; }
    private GameObject roundActions;
    private Button rematchButton;
    private Text rematchStatus;

    internal void SendRoundMessage(string message) => SendOnce(message);

    void Start()
    {
        ConstruirUIPrompt();
        if (KinektroSession.Role != KinektroRole.TutorialPc)
        {
            if (KinektroSession.Role == KinektroRole.GamePc)
            {
                pairedPeer = KinektroSession.Peer;
                if (pairedPeer != null) remoteIP = pairedPeer.ToString();
            }

            udpClient = new UdpClient(listenPort);
            running = true;
            receiveThread = new Thread(ReceiveLoop);
            receiveThread.IsBackground = true;
            receiveThread.Start();
        }

        ConstruirUIConexion();

        if (poseIdentifier == null) poseIdentifier = FindObjectOfType<PoseIdentifier>();
        if (poseIdentifier == null)
        {
            Debug.LogWarning("[CrossPC_KinectBridge] No se encontro un PoseIdentifier en la escena al arrancar - el texto de 'Detectando' en pantalla y cualquier prompt de pose van a quedar sin poder reconocer nada hasta que exista uno.");
        }

        // Misma fuente de datos que usa PoseIdentifier (Kinect real o mock), para que el
        // esqueleto en vivo de la esquina muestre exactamente lo mismo que se esta
        // evaluando. Si por algun motivo no esta asignado ahi, se busca un
        // KinectSourceProvider cualquiera en la escena como respaldo.
        IJointDataSource fuenteEsqueleto = poseIdentifier != null && poseIdentifier.sourceProvider != null
            ? poseIdentifier.sourceProvider.GetActiveSource()
            : null;
        if (fuenteEsqueleto == null)
        {
            var proveedorRespaldo = FindObjectOfType<KinectSourceProvider>();
            if (proveedorRespaldo != null) fuenteEsqueleto = proveedorRespaldo.GetActiveSource();
        }
        if (esqueletoMini != null) esqueletoMini.SetDataSource(fuenteEsqueleto);

        Debug.Log($"[CrossPC_KinectBridge] Escuchando a la PC del Oculus en el puerto UDP {listenPort}. Enviando a {remoteIP}:{remotePort}.");
    }

    // En Unity 2022 "Arial.ttf" como recurso incorporado ya no existe (fue reemplazado
    // por "LegacyRuntime.ttf") y devuelve null en silencio, dejando el Text sin fuente
    // (por eso no se veia NINGUN texto de este script, aunque los GameObjects estuvieran
    // activos). Probamos primero el nombre nuevo y si no esta, caemos al viejo.
    private Font ObtenerFuenteUI()
    {
        Font f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (f == null) f = Resources.GetBuiltinResource<Font>("Arial.ttf");
        return f;
    }

    // Canvas aparte, SIEMPRE activo (no depende de canvasMapeoGO ni canvasPromptGO), con
    // sorting order alto para quedar por encima de todo: un indicador chico en la esquina
    // superior derecha para confirmar a simple vista que los datos realmente estan viajando
    // entre las dos PCs en ambos sentidos (y hace cuanto fue el ultimo mensaje de cada lado).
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
        textoConexion.text = "PC A -> B: sin datos aun\nB -> PC A: sin datos aun";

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
        textoAlertaDesconexion.text = "¡ALERTA! JUGADOR A DESCONECTADO - Esperando a que se reconecte...";
        alertaGO.SetActive(false);

        // Texto de depuracion siempre visible: que pose esta reconociendo el sistema
        // AHORA MISMO, para poder mirarlo en pantalla mientras haces el gesto en vez de
        // tener que alternar con la Consola de Unity.
        var poseDebugGO = new GameObject("TextoPoseDetectada", typeof(RectTransform));
        poseDebugGO.transform.SetParent(canvasGO.transform, false);
        var poseDebugRT = poseDebugGO.GetComponent<RectTransform>();
        poseDebugRT.anchorMin = new Vector2(0f, 1f);
        poseDebugRT.anchorMax = new Vector2(0f, 1f);
        poseDebugRT.pivot = new Vector2(0f, 1f);
        poseDebugRT.anchoredPosition = new Vector2(20f, -20f);
        poseDebugRT.sizeDelta = new Vector2(760f, 70f);

        textoPoseDetectada = poseDebugGO.AddComponent<Text>();
        textoPoseDetectada.font = ObtenerFuenteUI();
        textoPoseDetectada.fontSize = 28;
        textoPoseDetectada.fontStyle = FontStyle.Bold;
        textoPoseDetectada.alignment = TextAnchor.UpperLeft;
        textoPoseDetectada.color = new Color(0.4f, 0.9f, 1f);
        textoPoseDetectada.text = "Detectando: (sin PoseIdentifier)";
    }

    // Se llama todos los frames (haya o no mensajes nuevos) para que el "hace X.Xs" del
    // indicador se siga actualizando en vivo, no solo cuando llega algo.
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

        textoConexion.text = $"PC A -> B: {recibido}\nB -> PC A: {enviado}";
        textoConexion.color = (recibidoOk && enviadoOk) ? new Color(0.4f, 1f, 0.5f) : new Color(1f, 0.75f, 0.3f);
    }

    // Se llama todos los frames: prende/apaga el banner de alerta segun si hace mas de
    // UMBRAL_DESCONEXION segundos que no llega nada de la PC A, y corta cualquier prompt
    // de pose en curso justo en el momento en que se detecta la desconexion (no en cada
    // frame despues). La musica de la PC A no depende de esto, sigue sonando igual.
    private void ActualizarAlertaDesconexion()
    {
        if (textoAlertaDesconexion == null) return;

        if (!huboRecibido)
        {
            textoAlertaDesconexion.gameObject.SetActive(false);
            return;
        }

        bool conectadoAhora = (Time.time - ultimoRecibidoTiempo) < UMBRAL_DESCONEXION;
        textoAlertaDesconexion.gameObject.SetActive(!conectadoAhora);

        if (conectadoPrevio && !conectadoAhora && PipelineActive)
        {
            pipelineCancelled = true;
            pendingPoses.Clear();
            StopPosePrompt();
        }

        conectadoPrevio = conectadoAhora;
    }

    // Agrega un contorno oscuro a un texto para que siga siendo legible aunque el fondo
    // animado cambie de color debajo (sin esto, un texto amarillo sobre un fondo amarillo
    // se volveria invisible un par de segundos cada ciclo de color).
    private void AgregarContorno(Text texto)
    {
        var outline = texto.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color(0f, 0f, 0f, 0.75f);
        outline.effectDistance = new Vector2(2.5f, -2.5f);
    }

    // Canvas armado por codigo (igual estilo que PoseMapperUI/DJPipelineEvaluator), pero
    // ahora pensado como una pantalla "a lo Just Dance" para el Jugador B: fondo colorido
    // animado con manchas flotantes, un icono grande e ilustrado de la pose pedida (con
    // una animacion de entrada tipo rebote), y confeti cuando la logra a tiempo. Todo esto
    // se arma con sprites generados localmente (Resources/PoseIcons y Resources/UI), sin
    // depender de ningun asset externo. Arranca oculto.
    private void ConstruirUIPrompt()
    {
        var canvasGO = new GameObject("PipelinePrompt_Canvas");
        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        var scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        canvasGO.AddComponent<GraphicRaycaster>();

        // Fondo a pantalla completa: sin esto, al ocultar la pantalla de mapeo
        // (PoseMapperUI) se veia la escena 3D de atras (la consola DJ, igual a lo que
        // ve el Jugador A). Con este fondo, la pantalla del Jugador B siempre muestra
        // una pantalla propia y limpia, nunca la vista 3D del otro jugador. Ahora, en vez
        // de un color fijo oscuro, su color lo anima FondoAnimadoUI (recorre el circulo
        // de matices lentamente) para que se sienta vivo y alegre.
        var fondoGO = new GameObject("FondoPantallaJuego", typeof(RectTransform));
        fondoGO.transform.SetParent(canvasGO.transform, false);
        var fondoRT = fondoGO.GetComponent<RectTransform>();
        fondoRT.anchorMin = Vector2.zero;
        fondoRT.anchorMax = Vector2.one;
        fondoRT.offsetMin = Vector2.zero;
        fondoRT.offsetMax = Vector2.zero;
        var fondoImg = fondoGO.AddComponent<Image>();
        fondoImg.color = new Color(0.05f, 0.05f, 0.09f, 1f);

        // Contenedor donde FondoAnimadoUI va a instanciar las "manchas" de color grandes
        // y suaves que flotan de un lado a otro (por codigo, en Start()).
        var manchasGO = new GameObject("ManchasFondo", typeof(RectTransform));
        manchasGO.transform.SetParent(canvasGO.transform, false);
        var manchasRT = manchasGO.GetComponent<RectTransform>();
        manchasRT.anchorMin = Vector2.zero;
        manchasRT.anchorMax = Vector2.one;
        manchasRT.offsetMin = Vector2.zero;
        manchasRT.offsetMax = Vector2.zero;

        var fondoAnim = fondoGO.AddComponent<FondoAnimadoUI>();
        fondoAnim.fondoBase = fondoImg;
        fondoAnim.spriteMancha = Resources.Load<Sprite>("UI/BlobSoft");
        fondoAnim.contenedorManchas = manchasRT;

        // "Spotlight": circulo suave y claro, fijo, detras de donde va a aparecer el
        // icono de la pose. Da un punto de foco constante para que el icono y los textos
        // se lean bien sin importar que color tenga el fondo en ese instante.
        var spotGO = new GameObject("SpotlightIcono", typeof(RectTransform));
        spotGO.transform.SetParent(canvasGO.transform, false);
        var spotRT = spotGO.GetComponent<RectTransform>();
        spotRT.anchorMin = new Vector2(0.5f, 0.5f);
        spotRT.anchorMax = new Vector2(0.5f, 0.5f);
        spotRT.pivot = new Vector2(0.5f, 0.5f);
        spotRT.anchoredPosition = new Vector2(0f, 60f);
        spotRT.sizeDelta = new Vector2(760f, 760f);
        var spotImg = spotGO.AddComponent<Image>();
        spotImg.sprite = Resources.Load<Sprite>("UI/BlobSoft");
        spotImg.color = new Color(1f, 1f, 1f, 0.85f);
        spotImg.raycastTarget = false;

        // Texto de estado general (entre rondas del pipeline): "esperando al jugador A",
        // y al terminar, el score final. Mientras hay una pose pedida, este texto se
        // oculta y le cede el lugar al icono/promptPoseText/promptResultadoText.
        var estadoGO = new GameObject("TextoEstado", typeof(RectTransform));
        estadoGO.transform.SetParent(canvasGO.transform, false);
        var estadoRT = estadoGO.GetComponent<RectTransform>();
        estadoRT.anchorMin = new Vector2(0.5f, 0.5f);
        estadoRT.anchorMax = new Vector2(0.5f, 0.5f);
        estadoRT.pivot = new Vector2(0.5f, 0.5f);
        estadoRT.anchoredPosition = Vector2.zero;
        estadoRT.sizeDelta = new Vector2(1700f, 400f);

        textoEstado = estadoGO.AddComponent<Text>();
        textoEstado.font = ObtenerFuenteUI();
        textoEstado.fontSize = 55;
        textoEstado.fontStyle = FontStyle.Bold;
        textoEstado.alignment = TextAnchor.MiddleCenter;
        textoEstado.color = Color.white;
        textoEstado.text = "Esperando a que el Jugador A presione Play...";
        AgregarContorno(textoEstado);

        // Icono grande e ilustrado de la pose que tiene que hacer el Jugador B (reemplaza
        // al texto plano de antes). El sprite se busca en Resources/PoseIcons/<nombrePose>
        // segun el nombre de la pose que llega en cada ronda - ver ObtenerSpritePose().
        var iconoGO = new GameObject("IconoGestoActual", typeof(RectTransform));
        iconoGO.transform.SetParent(canvasGO.transform, false);
        var iconoRT = iconoGO.GetComponent<RectTransform>();
        iconoRT.anchorMin = new Vector2(0.5f, 0.5f);
        iconoRT.anchorMax = new Vector2(0.5f, 0.5f);
        iconoRT.pivot = new Vector2(0.5f, 0.5f);
        poseIconPosition = new Vector2(0f, 60f);
        iconoRT.anchoredPosition = poseIconPosition;
        iconoRT.sizeDelta = new Vector2(560f, 560f);

        iconoGestoActual = iconoGO.AddComponent<Image>();
        iconoGestoActual.preserveAspect = true;
        iconoGestoActual.raycastTarget = false;
        animadorIcono = iconoGO.AddComponent<SpriteLoopAnimator>();
        animadorIcono.cuadrosPorSegundo = 12f;
        iconoGO.SetActive(false);

        // Etiqueta con el nombre amigable de la pose, debajo del icono.
        var promptGO = new GameObject("PromptPoseText", typeof(RectTransform));
        promptGO.transform.SetParent(canvasGO.transform, false);
        var rt = promptGO.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0.5f, 0.5f);
        rt.anchorMax = new Vector2(0.5f, 0.5f);
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = new Vector2(0f, -270f);
        rt.sizeDelta = new Vector2(1700f, 140f);

        promptPoseText = promptGO.AddComponent<Text>();
        promptPoseText.font = ObtenerFuenteUI();
        promptPoseText.fontSize = 64;
        promptPoseText.fontStyle = FontStyle.Bold;
        promptPoseText.alignment = TextAnchor.MiddleCenter;
        promptPoseText.color = new Color(1f, 0.95f, 0.3f);
        promptPoseText.text = "";
        AgregarContorno(promptPoseText);
        promptGO.SetActive(false);

        var resultGO = new GameObject("PromptResultadoText", typeof(RectTransform));
        resultGO.transform.SetParent(canvasGO.transform, false);
        var rt2 = resultGO.GetComponent<RectTransform>();
        rt2.anchorMin = new Vector2(0.5f, 0.5f);
        rt2.anchorMax = new Vector2(0.5f, 0.5f);
        rt2.pivot = new Vector2(0.5f, 0.5f);
        rt2.anchoredPosition = new Vector2(0f, -380f);
        rt2.sizeDelta = new Vector2(1100f, 140f);

        promptResultadoText = resultGO.AddComponent<Text>();
        promptResultadoText.font = ObtenerFuenteUI();
        promptResultadoText.fontSize = 70;
        promptResultadoText.fontStyle = FontStyle.Bold;
        promptResultadoText.alignment = TextAnchor.MiddleCenter;
        promptResultadoText.color = Color.white;
        promptResultadoText.text = "";
        AgregarContorno(promptResultadoText);
        resultGO.SetActive(false);

        // Puntaje en vivo (poses del pipeline + bonus de baile libre), siempre visible
        // arriba de la pantalla mientras dura la partida - independiente de si hay un
        // prompt, baile libre, o la pantalla de "esperando" en el medio.
        var scoreGO = new GameObject("TextoScoreLive", typeof(RectTransform));
        scoreGO.transform.SetParent(canvasGO.transform, false);
        var scoreRT = scoreGO.GetComponent<RectTransform>();
        scoreRT.anchorMin = new Vector2(0.5f, 1f);
        scoreRT.anchorMax = new Vector2(0.5f, 1f);
        scoreRT.pivot = new Vector2(0.5f, 1f);
        scoreRT.anchoredPosition = new Vector2(0f, -36f);
        scoreRT.sizeDelta = new Vector2(1000f, 60f);

        textoScoreLive = scoreGO.AddComponent<Text>();
        textoScoreLive.font = ObtenerFuenteUI();
        textoScoreLive.fontSize = 32;
        textoScoreLive.fontStyle = FontStyle.Bold;
        textoScoreLive.alignment = TextAnchor.MiddleCenter;
        textoScoreLive.color = new Color(1f, 0.95f, 0.3f);
        textoScoreLive.text = "";
        AgregarContorno(textoScoreLive);

        // Contenedor de confeti, siempre arriba de todo lo demas en este canvas, para que
        // las particulas se vean por encima del icono y los textos cuando se logra la pose.
        var confettiGO = new GameObject("ConfettiContenedor", typeof(RectTransform));
        confettiGO.transform.SetParent(canvasGO.transform, false);
        var confettiRT = confettiGO.GetComponent<RectTransform>();
        confettiRT.anchorMin = Vector2.zero;
        confettiRT.anchorMax = Vector2.one;
        confettiRT.offsetMin = Vector2.zero;
        confettiRT.offsetMax = Vector2.zero;
        confetti = confettiGO.AddComponent<ConfettiEffectUI>();
        confetti.spriteConfeti = Resources.Load<Sprite>("UI/ConfettiDot");

        // Esqueleto en vivo, chico, abajo a la izquierda: para que el jugador vea en
        // todo momento los movimientos que esta haciendo mientras juega (no solo el
        // icono estatico de la pose pedida). La fuente de datos se asigna en Start().
        var panelEsqueletoMiniGO = new GameObject("PanelEsqueletoMini", typeof(RectTransform), typeof(Image));
        panelEsqueletoMiniGO.transform.SetParent(canvasGO.transform, false);
        var panelEsqueletoMiniRT = panelEsqueletoMiniGO.GetComponent<RectTransform>();
        panelEsqueletoMiniRT.anchorMin = new Vector2(0f, 0f);
        panelEsqueletoMiniRT.anchorMax = new Vector2(0f, 0f);
        panelEsqueletoMiniRT.pivot = new Vector2(0f, 0f);
        panelEsqueletoMiniRT.anchoredPosition = new Vector2(20f, 20f);
        panelEsqueletoMiniRT.sizeDelta = new Vector2(300f, 300f);
        panelEsqueletoMiniGO.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.35f);
        esqueletoMini = panelEsqueletoMiniGO.AddComponent<SkeletonOverlay2D>();
        esqueletoMini.Inicializar(panelEsqueletoMiniRT);

        if (RoundFlow != null)
        {
            var actions = KinektroGameScene.CreateRoundRect("Opciones de partida", canvasGO.transform,
                new Vector2(0f, -250f), new Vector2(900f, 200f));
            roundActions = actions.gameObject;
            rematchStatus = KinektroGameScene.CreateRoundRect("Estado", actions, new Vector2(0f, 45f),
                new Vector2(860f, 62f)).gameObject.AddComponent<Text>();
            rematchStatus.font = ObtenerFuenteUI();
            rematchStatus.fontSize = 30;
            rematchStatus.color = Color.white;
            rematchStatus.alignment = TextAnchor.MiddleCenter;
            rematchStatus.raycastTarget = false;
            AgregarContorno(rematchStatus);
            rematchButton = KinektroGameScene.CreateRoundButton(actions, "Revancha", new Vector2(-185f, -25f),
                new Vector2(330f, 64f), false, RoundFlow.VoteRematch);
            KinektroGameScene.CreateRoundButton(actions, "Volver al menú", new Vector2(185f, -25f),
                new Vector2(330f, 64f), false, RoundFlow.LeaveRound);
            roundActions.SetActive(false);
        }

        canvasPromptGO = canvasGO;
        canvasGO.SetActive(false);
    }

    // Busca (y cachea) el sprite ilustrado de una pose en Resources/PoseIcons/<nombrePose>.
    // Si no existe un archivo con ese nombre, devuelve null y se avisa una sola vez por
    // consola - la ronda sigue funcionando igual, simplemente no se ve el icono.
    private Sprite ObtenerSpritePose(string nombrePose)
    {
        if (cacheSpritesPose.TryGetValue(nombrePose, out var cacheado)) return cacheado;

        Sprite s = Resources.Load<Sprite>("PoseIcons/" + nombrePose);
        cacheSpritesPose[nombrePose] = s;
        if (s == null)
        {
            Debug.LogWarning($"[CrossPC_KinectBridge] No encontre Assets/Resources/PoseIcons/{nombrePose}.png - esa pose se va a mostrar sin icono.");
        }
        return s;
    }

    // Busca (y cachea) los cuadros de la animacion en loop de una pose, en
    // Resources/PoseIconsAnim/<nombrePose>/frame_00..NN. Si no existe esa carpeta para
    // esa pose, devuelve un arreglo vacio y el icono cae de nuevo al sprite estatico
    // (ObtenerSpritePose) - no hay ningun requisito de tener los dos, cualquiera de los
    // dos solo funciona igual.
    private Sprite[] ObtenerCuadrosPose(string nombrePose)
    {
        if (cacheCuadrosPose.TryGetValue(nombrePose, out var cacheado)) return cacheado;

        Sprite[] cuadros = Resources.LoadAll<Sprite>("PoseIconsAnim/" + nombrePose)
            .OrderBy(s => s.name)
            .ToArray();
        cacheCuadrosPose[nombrePose] = cuadros;
        return cuadros;
    }

    // Animacion de entrada "pop" (como las notas de un juego de ritmo): el icono arranca
    // chico, se pasa de tamano y vuelve a su escala normal, para que la aparicion de cada
    // pose nueva se sienta con energia en vez de aparecer de golpe sin mas.
    private IEnumerator AnimarEntradaIcono()
    {
        if (iconoGestoActual == null) yield break;
        var rt = iconoGestoActual.rectTransform;
        float t = 0f;
        const float duracion = 0.35f;
        while (t < duracion)
        {
            t += Time.deltaTime;
            float p = Mathf.Clamp01(t / duracion);
            float escala = p < 0.7f
                ? Mathf.Lerp(0.2f, 1.15f, p / 0.7f)
                : Mathf.Lerp(1.15f, 1f, (p - 0.7f) / 0.3f);
            rt.localScale = Vector3.one * escala;
            yield return null;
        }
        rt.localScale = Vector3.one;
    }

    // Sacudida corta del icono cuando el Jugador B no llega a tiempo con la pose, para
    // que el "FALLASTE" se sienta en el icono y no solo en el texto de abajo.
    private IEnumerator AnimarFalloIcono()
    {
        if (iconoGestoActual == null) yield break;
        var rt = iconoGestoActual.rectTransform;
        Vector2 posOriginal = rt.anchoredPosition;
        float t = 0f;
        const float duracion = 0.4f;
        while (t < duracion)
        {
            t += Time.deltaTime;
            float offset = Mathf.Sin(t * 40f) * 18f * (1f - (t / duracion));
            rt.anchoredPosition = posOriginal + new Vector2(offset, 0f);
            yield return null;
        }
        rt.anchoredPosition = posOriginal;
    }

    // Arranca (o reinicia) el loop de "baile libre": mientras el pipeline esta corriendo
    // y no hay ningun gesto pedido en pantalla, el icono se queda animado cambiando de
    // pose cada "segundosPorPoseBaileLibre" segundos, en vez de quedar vacio/estatico
    // esperando el proximo PIPELINE_HIT.
    private void IniciarBaileLibre()
    {
        if (!permitirBaileLibre) return;
        if (baileLibreCoroutine != null) StopCoroutine(baileLibreCoroutine);
        baileLibreCoroutine = StartCoroutine(BaileLibreRoutine());
    }

    // Corta el loop de baile libre (se llama justo antes de mostrar el prompt de un
    // gesto real, y al cerrarse la ventana del pipeline).
    private void DetenerBaileLibre()
    {
        if (baileLibreCoroutine != null)
        {
            StopCoroutine(baileLibreCoroutine);
            baileLibreCoroutine = null;
        }
        if (feedbackPoseLibreCoroutine != null)
        {
            StopCoroutine(feedbackPoseLibreCoroutine);
            feedbackPoseLibreCoroutine = null;
        }
    }

    private IEnumerator BaileLibreRoutine()
    {
        List<string> poses = (posesBaileLibre != null && posesBaileLibre.Count > 0)
            ? posesBaileLibre
            : mapeoControlAPose.Select(m => m.nombrePose).Distinct().ToList();

        if (poses.Count == 0 || iconoGestoActual == null) yield break;

        if (poseIdentifier == null) poseIdentifier = FindObjectOfType<PoseIdentifier>();

        if (promptResultadoText != null) promptResultadoText.gameObject.SetActive(false);
        if (textoEstado != null) textoEstado.gameObject.SetActive(false);
        iconoGestoActual.gameObject.SetActive(true);

        int indice = UnityEngine.Random.Range(0, poses.Count);
        int lastSample = poseIdentifier != null ? poseIdentifier.SampleVersion : 0;
        while (true)
        {
            string pose = poses[indice % poses.Count];
            Sprite[] cuadros = ObtenerCuadrosPose(pose);
            if (cuadros != null && cuadros.Length > 0)
            {
                iconoGestoActual.sprite = cuadros[0];
                animadorIcono?.SetCuadros(cuadros);
            }
            // Atenuado apenas (no blanco solido) para que se note que es de relleno/
            // bonus y no un reto obligatorio - pero ya no tan transparente como para
            // que cueste verlo. Se restaura a blanco solido en PromptGestoRoutine.
            iconoGestoActual.color = new Color(1f, 1f, 1f, 0.8f);
            if (promptPoseText != null)
            {
                promptPoseText.gameObject.SetActive(true);
                promptPoseText.color = new Color(0.55f, 0.85f, 0.95f);
                string nombreAmigable = NombresAmigablesPose.TryGetValue(pose, out var n) ? n : pose.ToUpperInvariant();
                promptPoseText.text = $"BONUS (opcional): {nombreAmigable}";
            }

            bool yaPuntuada = false;
            float tiempoEnEstaPose = 0f;
            while (tiempoEnEstaPose < segundosPorPoseBaileLibre)
            {
                if (!yaPuntuada && poseIdentifier != null && poseIdentifier.isActiveAndEnabled &&
                    poseIdentifier.SampleVersion != lastSample)
                {
                    lastSample = poseIdentifier.SampleVersion;
                    if (poseIdentifier.PoseActualReconocida == pose)
                    {
                        yaPuntuada = true;
                        posesLibresDone++;
                        ActualizarScoreLive();
                        if (feedbackPoseLibreCoroutine != null) StopCoroutine(feedbackPoseLibreCoroutine);
                        feedbackPoseLibreCoroutine = StartCoroutine(FeedbackPoseLibreRoutine());
                    }
                }

                tiempoEnEstaPose += Time.deltaTime;
                yield return null;
            }

            indice++;
        }
    }

    // Flash chico de "¡BIEN!" cuando se acierta una pose libre durante el baile libre -
    // mismo espiritu que el feedback de un reto real, pero sin interrumpir el baile
    // (vuelve solo al texto "BONUS: <pose>" de la pose que este sonando en ese momento).
    private IEnumerator FeedbackPoseLibreRoutine()
    {
        if (confetti != null && iconoGestoActual != null)
            confetti.Explotar(iconoGestoActual.rectTransform.anchoredPosition);

        if (promptPoseText != null)
        {
            promptPoseText.text = $"¡BIEN! +{PuntosPorPoseLibre}";
            promptPoseText.color = new Color(0.3f, 1f, 0.45f);
        }

        yield return new WaitForSecondsRealtime(PoseFeedbackSeconds);
        feedbackPoseLibreCoroutine = null;
    }

    // Simula una corrida completa del pipeline SIN que la PC A este corriendo ni haya
    // tocado Play: arma/muestra la pantalla de juego igual que MostrarPantallaJuego(),
    // esconde la pantalla de mapeo/debug si estaba abierta, y pide "cantidadGestosSimulados"
    // gestos en secuencia (ciclando por las poses que ya tenes grabadas), pasando por EL
    // MISMO codigo (HandlePipelineWindowOpen/PromptGestoRoutine/HandlePipelineWindowClose)
    // que se usa en una corrida real - la unica diferencia es de donde viene el disparo.
    // El reconocimiento de pose sigue siendo el real: necesitas estar parado frente al
    // Kinect haciendo los gestos para que se marque BIEN/FALLASTE.
    private IEnumerator SimularPipelineDePrueba()
    {
        canvasPromptGO.SetActive(true);
        var mapper = FindObjectOfType<PoseMapperUI>();
        if (mapper != null) mapper.OcultarMapeo();

        previousRequestedPose = null;
        string[] posesDePrueba =
        {
            "BrazosArriba", "DerechaArriba", "IzquierdaArriba", "neutro",
            "RodillaDerechaArriba", "RodillaIzquierdaArriba",
            "BrazosArribaDerecha", "BrazosArribaIzquierda",
            "BrazoRodillaDerecha", "BrazoRodillaIzquierda",
        };

        int logradas = 0;
        for (int i = 0; i < cantidadGestosSimulados; i++)
        {
            string pose = posesDePrueba[i % posesDePrueba.Length];
            yield return PromptGestoRoutine(pose, logrado => { if (logrado) logradas++; });
            if (i + 1 < cantidadGestosSimulados)
                yield return new WaitForSecondsRealtime(pausaEntreGestosSimulados);
        }

        MostrarResumen(0, logradas, cantidadGestosSimulados);
        simulacionPruebaActual = null;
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

        if (Time.time >= proximoPingTiempo)
        {
            SendPlayerReadiness();
            RoundFlow?.RepeatRoundMessages();
            proximoPingTiempo = Time.time + INTERVALO_PING;
        }

        if (permitirModoPrueba && (RoundFlow == null || KinektroSession.Role == KinektroRole.TutorialPc) &&
            !PipelineActive && simulacionPruebaActual == null &&
            Keyboard.current != null && Keyboard.current[teclaSimularPipeline].wasPressedThisFrame)
            simulacionPruebaActual = StartCoroutine(SimularPipelineDePrueba());

        ProcesarSiguientePose();
        ActualizarTextoPoseDetectada();
    }

    // Texto de depuracion siempre visible (independiente de si hay una ronda de pipeline
    // activa o no) con la pose que el sistema esta reconociendo en este instante, para
    // poder pararse frente al Kinect y ver el resultado sin tener que mirar la Consola.
    private void ActualizarTextoPoseDetectada()
    {
        if (textoPoseDetectada == null) return;

        if (poseIdentifier == null)
        {
            textoPoseDetectada.text = "Detectando: (no hay PoseIdentifier en la escena)";
            textoPoseDetectada.color = new Color(1f, 0.4f, 0.4f);
            return;
        }

        if (!poseIdentifier.gameObject.activeInHierarchy || !poseIdentifier.enabled)
        {
            textoPoseDetectada.text = "Detectando: (PoseIdentifier desactivado)";
            textoPoseDetectada.color = new Color(1f, 0.4f, 0.4f);
            return;
        }

        string detectado = poseIdentifier.PoseActualReconocida;
        textoPoseDetectada.text = string.IsNullOrEmpty(detectado) ? "Detectando: (ninguna pose)" : $"Detectando: {detectado}";
        textoPoseDetectada.color = new Color(0.4f, 0.9f, 1f);
    }

    private void HandleMessage(string message)
    {
        string[] parts = message.Split('|');
        if (parts.Length == 0) return;

        huboRecibido = true;
        ultimoRecibidoTiempo = Time.time;
        ultimoRecibidoMsg = parts[0];

        switch (parts[0])
        {
            case "PING":
                break; // solo sirve para confirmar que la PC A sigue conectada

            case "REMATCH_VOTE":
            case "REMATCH_BEGIN":
            case "SESSION_LEAVE":
                RoundFlow?.HandleRoundMessage(parts);
                break;

            case "WINDOW_OPEN":
                if (parts.Length >= 3) HandleWindowOpen(parts[1], parts[2]);
                break;

            case "WINDOW_CLOSE":
                if (parts.Length >= 2) HandleWindowClose(parts[1]);
                break;

            case "FADER":
                if (parts.Length >= 3) HandleFader(parts[1], parts[2]);
                break;

            case "PIPELINE_WINDOW_OPEN":
                if (parts.Length == 2 && long.TryParse(parts[1], out long openSession) && openSession > 0)
                    HandlePipelineWindowOpen(openSession);
                break;

            case "PIPELINE_HIT":
                if (IsCurrentPipeline(parts) && parts.Length == 4 &&
                    int.TryParse(parts[2], out int poseId) && poseId > 0)
                    HandlePipelineHit(poseId, parts[3]);
                break;

            case "PIPELINE_STEP":
                if (IsCurrentPipeline(parts) && PasoKinectRecibido.Leer(parts, out var paso) &&
                    int.TryParse(parts[2], out int pasoId) && pasoId > 0)
                    RegistrarPaso(pasoId, paso);
                break;

            case "PIPELINE_WINDOW_CLOSE":
                if (IsCurrentPipeline(parts) && parts.Length == 4 &&
                    int.TryParse(parts[2], out int lastPoseId) && lastPoseId >= 0 &&
                    int.TryParse(parts[3], out int djScore))
                    HandlePipelineWindowClose(lastPoseId, djScore);
                break;

            default:
                Debug.LogWarning($"[CrossPC_KinectBridge] Mensaje no reconocido: {message}");
                break;
        }
    }

    private void HandleWindowOpen(string channelStr, string slotsCsv)
    {
        if (!int.TryParse(channelStr, out int channel)) return;

        var slots = new HashSet<int>();
        foreach (string s in slotsCsv.Split(','))
        {
            if (int.TryParse(s, out int slot)) slots.Add(slot);
        }

        windowOpenByChannel[channel] = true;
        availableEffectsByChannel[channel] = slots;

        Debug.Log($"[CrossPC_KinectBridge] Ventana ABIERTA canal {channel}. Efectos disponibles: {string.Join(",", slots)}");
    }

    private void HandleWindowClose(string channelStr)
    {
        if (!int.TryParse(channelStr, out int channel)) return;

        windowOpenByChannel[channel] = false;
        Debug.Log($"[CrossPC_KinectBridge] Ventana CERRADA canal {channel}.");
    }

    private void HandleFader(string channelStr, string valueStr)
    {
        if (!int.TryParse(channelStr, out int channel)) return;
        if (!float.TryParse(valueStr, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float value01)) return;

        lastFaderByChannel[channel] = Mathf.Clamp01(value01);
    }

    // --- Pipeline de DJPipelineEvaluator (PC A): por ahora solo logueamos, es la prueba
    // chica para confirmar que el dato llega bien antes de conectarlo con gestos reales. ---

    // Llamado desde PoseMapperUI apenas termina la calibracion del jugador nuevo: muestra
    // esta pantalla (propia, con fondo opaco) con el mensaje de espera hasta que el
    // Jugador A arranque el pipeline.
    internal void SetPlayerCalibrated(bool calibrated)
    {
        playerCalibrated = calibrated;
        SendPlayerReadiness();
    }

    private void SendPlayerReadiness()
    {
        bool ready = KinektroSession.Role == KinektroRole.GamePc && playerCalibrated &&
            canvasPromptGO != null && canvasPromptGO.activeInHierarchy;
        string status = ready ? "PLAYER_READY" : "PING";
        SendOnce(RoundFlow != null ? $"{status}|{RoundFlow.ReadinessRound}" : status);
    }

    internal void RecalibrateForRematch()
    {
        CalibracionJugador.Limpiar();
        OcultarPantallaJuego();
        pipelineFinished = false;
        pipelineCancelled = true;
        if (roundActions != null) roundActions.SetActive(false);
        SetPlayerCalibrated(false);
    }

    public void MostrarPantallaJuego()
    {
        if (canvasPromptGO == null) return;
        canvasPromptGO.SetActive(true);

        if (pipelineFinished)
        {
            MostrarResumen(finalDjScore, posesDone, posesAssigned);
        }
        else if (promptCoroutineActual == null && simulacionPruebaActual == null)
        {
            textoEstado.gameObject.SetActive(true);
            textoEstado.color = Color.white;
            string idle = KinektroSession.Role == KinektroRole.TutorialPc
                ? "Presiona P para practicar las poses."
                : "Esperando al Jugador A...";
            textoEstado.text = PipelineActive ? "Esperando el siguiente reto..." : idle;
        }
    }

    public void OcultarPantallaJuego()
    {
        if (canvasPromptGO == null) return;
        if (simulacionPruebaActual != null)
        {
            StopCoroutine(simulacionPruebaActual);
            simulacionPruebaActual = null;
        }

        StopPosePrompt();
        canvasPromptGO.SetActive(false);
    }

    private bool IsCurrentPipeline(string[] parts) =>
        pipelineSession != 0 && parts.Length >= 2 && long.TryParse(parts[1], out long session) &&
        session == pipelineSession;

    private void HandlePipelineWindowOpen(long session)
    {
        if (session < pipelineSession || (session != pipelineSession && !playerCalibrated && RoundFlow != null)) return;
        if (session != pipelineSession)
        {
            if (simulacionPruebaActual != null)
            {
                StopCoroutine(simulacionPruebaActual);
                simulacionPruebaActual = null;
            }

            StopPosePrompt();
            pipelineSession = session;
            nextPoseId = 1;
            ultimoResultadoPose = 0f;
            finalPoseId = -1;
            finalDjScore = 0;
            posesAssigned = 0;
            posesDone = 0;
            posesLibresDone = 0;
            pipelineFinished = false;
            pipelineCancelled = false;
            if (roundActions != null) roundActions.SetActive(false);
            previousRequestedPose = null;
            pendingPoses.Clear();
            poseResults.Clear();

            textoEstado.color = Color.white;
            textoEstado.text = "Esperando el primer reto...";
            textoEstado.gameObject.SetActive(true);
            ActualizarScoreLive();
            IniciarBaileLibre();
        }

        if (pipelineCancelled)
            SendOnce($"PIPELINE_CANCELLED|{session}");
        else
            SendOnce($"PIPELINE_OPEN_ACK|{session}");
    }

    private void HandlePipelineHit(int poseId, string controlStr)
    {
        string pose = null;
        if (Enum.TryParse(controlStr, out DJControlTarget control))
        {
            foreach (var mapeo in mapeoControlAPose)
            {
                if (mapeo.control != control) continue;
                pose = mapeo.nombrePose;
                break;
            }
        }

        RegistrarPaso(poseId, new PasoKinectRecibido(pose, 0f, segundosParaHacerGesto));
    }

    private void RegistrarPaso(int poseId, PasoKinectRecibido paso)
    {
        if (pipelineCancelled)
            SendOnce($"PIPELINE_CANCELLED|{pipelineSession}");
        else if (poseResults.TryGetValue(poseId, out string respuesta))
            SendOnce(respuesta);
        else if (PipelineActive && !pendingPoses.ContainsKey(poseId) &&
            (finalPoseId < 0 || poseId <= finalPoseId))
            pendingPoses.Add(poseId, (paso, Time.unscaledTime));
    }

    private void ProcesarSiguientePose()
    {
        if (!PipelineActive || promptCoroutineActual != null) return;

        while (pendingPoses.TryGetValue(nextPoseId, out var reto))
        {
            int poseId = nextPoseId;
            if (string.IsNullOrEmpty(reto.Paso.Pose))
            {
                GuardarResultadoPose(poseId, -1);
                continue;
            }

            if (!canvasPromptGO.activeInHierarchy) return;

            promptCoroutineActual = StartCoroutine(JugarRetoDePose(poseId, reto.Paso, reto.Llegada));
            return;
        }

        if (finalPoseId < 0 || nextPoseId <= finalPoseId) return;

        pipelineFinished = true;
        RoundFlow?.ShowRoundResult(pipelineSession);
        MostrarResumen(finalDjScore, posesDone, posesAssigned);
        SendOnce($"PIPELINE_COMPLETE|{pipelineSession}");
    }

    private IEnumerator JugarRetoDePose(int poseId, PasoKinectRecibido paso, float llegada)
    {
        float espera = Mathf.Max(0f, Mathf.Max(llegada, ultimoResultadoPose) + paso.Espera - Time.unscaledTime);
        if (espera > 0f) yield return new WaitForSecondsRealtime(espera);
        yield return PromptGestoRoutine(paso.Pose, logrado => GuardarResultadoPose(poseId, logrado ? 1 : 0), paso.Ventana);
        promptCoroutineActual = null;
    }

    private void GuardarResultadoPose(int poseId, int result)
    {
        if (!pendingPoses.Remove(poseId, out var reto)) return;
        string respuesta = $"PIPELINE_RESULT|{pipelineSession}|{poseId}|{result}";
        if (reto.Paso.Retorno != null)
            respuesta += "|" + (result == 1 ? reto.Paso.Retorno : "NULL|0|0|NULL");
        poseResults.Add(poseId, respuesta);
        ultimoResultadoPose = Time.unscaledTime;
        nextPoseId++;
        if (result >= 0) posesAssigned++;
        if (result == 1) posesDone++;
        ActualizarScoreLive();
        SendOnce(respuesta);
    }

    // Arma el texto del puntaje en vivo a partir de los contadores locales: los pasos
    // reales del pipeline (posesDone, 100 puntos cada uno) y el bonus de las poses
    // libres bailadas de pura casualidad (posesLibresDone, un cuarto de eso cada una).
    // El "Puntos DJ" de la consola (finalDjScore) recien se conoce al final de la
    // ronda, asi que no entra en este total parcial - ver MostrarResumen para el
    // puntaje final completo del equipo.
    private void ActualizarScoreLive()
    {
        if (textoScoreLive == null) return;
        int puntosKinect = posesDone * DJPipelineRules.PointsPerPose + posesLibresDone * PuntosPorPoseLibre;
        textoScoreLive.text = posesLibresDone > 0
            ? $"Puntos Kinect: {puntosKinect}  ({posesDone}/{posesAssigned} pipeline + {posesLibresDone} bonus)"
            : $"Puntos Kinect: {puntosKinect}  ({posesDone}/{posesAssigned})";
    }

    private void StopPosePrompt()
    {
        DetenerBaileLibre();
        if (promptCoroutineActual != null)
        {
            StopCoroutine(promptCoroutineActual);
            promptCoroutineActual = null;
        }

        ClearPosePrompt();
    }

    private void ClearPosePrompt()
    {
        if (animacionIconoActual != null)
        {
            StopCoroutine(animacionIconoActual);
            animacionIconoActual = null;
        }

        promptPoseText.gameObject.SetActive(false);
        promptResultadoText.gameObject.SetActive(false);
        iconoGestoActual.gameObject.SetActive(false);
        iconoGestoActual.rectTransform.anchoredPosition = poseIconPosition;
        iconoGestoActual.rectTransform.localScale = Vector3.one;
    }

    private IEnumerator PromptGestoRoutine(string poseEsperada, Action<bool> onResolved, float? ventana = null)
    {
        if (poseIdentifier == null) poseIdentifier = FindObjectOfType<PoseIdentifier>();

        DetenerBaileLibre();

        if (textoEstado != null) textoEstado.gameObject.SetActive(false);
        promptResultadoText.gameObject.SetActive(false);
        promptPoseText.gameObject.SetActive(true);
        promptPoseText.color = new Color(1f, 0.95f, 0.3f);

        string nombreAmigable = NombresAmigablesPose.TryGetValue(poseEsperada, out var n)
            ? n
            : poseEsperada.ToUpperInvariant();
        // Preferimos la animacion en loop (PoseIconsAnim) sobre el sprite estatico - si
        // esa pose no tiene cuadros animados generados, cae de nuevo al sprite fijo de
        // siempre (PoseIcons), asi nunca se rompe nada por una pose nueva sin animar.
        Sprite[] cuadros = ObtenerCuadrosPose(poseEsperada);
        bool hayAnimacion = cuadros != null && cuadros.Length > 0;
        Sprite sprite = hayAnimacion ? cuadros[0] : ObtenerSpritePose(poseEsperada);

        if (iconoGestoActual != null)
        {
            iconoGestoActual.sprite = sprite;
            iconoGestoActual.gameObject.SetActive(sprite != null);
            iconoGestoActual.color = Color.white;

            if (animadorIcono != null)
            {
                animadorIcono.SetCuadros(hayAnimacion ? cuadros : null);
            }

            if (sprite != null)
            {
                if (animacionIconoActual != null) StopCoroutine(animacionIconoActual);
                animacionIconoActual = StartCoroutine(AnimarEntradaIcono());
            }
        }

        promptPoseText.text = nombreAmigable;
        int lastSample = poseIdentifier != null ? poseIdentifier.SampleVersion : 0;
        bool requiereSoltar = previousRequestedPose == poseEsperada &&
            poseIdentifier != null && poseIdentifier.PoseActualReconocida == poseEsperada;
        if (requiereSoltar) promptPoseText.text += "  |  Suelta y repite";

        float deadline = Time.unscaledTime + Mathf.Max(0f, ventana ?? segundosParaHacerGesto);
        bool logrado = false;
        while (Time.unscaledTime < deadline)
        {
            if (poseIdentifier != null && poseIdentifier.isActiveAndEnabled && poseIdentifier.SampleVersion != lastSample)
            {
                lastSample = poseIdentifier.SampleVersion;
                string detectada = poseIdentifier.PoseActualReconocida;
                if (!requiereSoltar && detectada == poseEsperada)
                {
                    logrado = true;
                    break;
                }

                if (requiereSoltar && detectada != poseEsperada && poseIdentifier.HasTrackedPoseSample)
                {
                    requiereSoltar = false;
                    promptPoseText.text = nombreAmigable;
                }
            }

            yield return null;
        }

        if (!logrado)
        {
            string detectadoFinal = poseIdentifier != null ? (poseIdentifier.PoseActualReconocida ?? "(ninguna)") : "(poseIdentifier null)";
            Debug.LogWarning($"[CrossPC_KinectBridge] FALLASTE: se pidio '{poseEsperada}', nunca detecto esa pose a tiempo (ultima deteccion: '{detectadoFinal}').");
        }
        promptPoseText.gameObject.SetActive(false);
        promptResultadoText.gameObject.SetActive(true);
        promptResultadoText.text = logrado ? "¡BIEN!" : "FALLASTE";
        previousRequestedPose = poseEsperada;
        promptResultadoText.color = logrado ? new Color(0.3f, 1f, 0.45f) : new Color(1f, 0.3f, 0.3f);

        if (iconoGestoActual != null && iconoGestoActual.gameObject.activeSelf)
        {
            if (logrado && confetti != null)
            {
                confetti.Explotar(iconoGestoActual.rectTransform.anchoredPosition);
            }
            else if (!logrado)
            {
                if (animacionIconoActual != null) StopCoroutine(animacionIconoActual);
                animacionIconoActual = StartCoroutine(AnimarFalloIcono());
            }
        }

        onResolved(logrado);
        yield return new WaitForSecondsRealtime(PoseFeedbackSeconds);
        ClearPosePrompt();
        if (PipelineActive && finalPoseId < 0) IniciarBaileLibre();
    }

    private void HandlePipelineWindowClose(int lastPoseId, int djScore)
    {
        DetenerBaileLibre();

        if (pipelineCancelled)
            SendOnce($"PIPELINE_CANCELLED|{pipelineSession}");
        else if (pipelineFinished)
            SendOnce($"PIPELINE_COMPLETE|{pipelineSession}");
        else
        {
            finalPoseId = lastPoseId;
            finalDjScore = djScore;
        }
    }

    private void MostrarResumen(int puntosDj, int logradas, int asignadas)
    {
        textoEstado.gameObject.SetActive(true);
        textoEstado.color = new Color(0.6f, 0.85f, 1f);
        textoEstado.text = DJPipelineRules.TeamScore(puntosDj, logradas, asignadas);
        DetenerBaileLibre();
        ClearPosePrompt();
        if (roundActions != null) roundActions.SetActive(true);
        RefreshRoundActions();
    }

    internal void RefreshRoundActions()
    {
        if (roundActions == null) return;
        rematchButton.gameObject.SetActive(KinektroSession.Role == KinektroRole.GamePc);
        rematchButton.interactable = RoundFlow.CanVote;
        rematchStatus.text = RoundFlow.RematchStatus;
    }

    /// <summary>Util para que la UI/voz de esta PC sepa si puede ofrecer seleccion de efecto ahora mismo.</summary>
    public bool IsWindowOpen(int channel) => windowOpenByChannel.TryGetValue(channel, out bool open) && open;

    public IReadOnlyCollection<int> GetAvailableEffects(int channel) =>
        availableEffectsByChannel.TryGetValue(channel, out var slots) ? (IReadOnlyCollection<int>)slots : Array.Empty<int>();

    public float GetLastFader(int channel) => lastFaderByChannel.TryGetValue(channel, out float v) ? v : 0f;

    // --- Callbacks para cablear en el Inspector desde GestureDetector (eventos de esta PC) ---

    public void OnLeftHandRaised() => SendReliable("HAND_RAISED|LEFT");
    public void OnLeftHandLowered() => SendReliable("HAND_LOWERED|LEFT");
    public void OnRightHandRaised() => SendReliable("HAND_RAISED|RIGHT");
    public void OnRightHandLowered() => SendReliable("HAND_LOWERED|RIGHT");

    public void OnLeftHandHeightChanged(float value01) => SendOnce($"HAND_HEIGHT|LEFT|{value01.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
    public void OnRightHandHeightChanged(float value01) => SendOnce($"HAND_HEIGHT|RIGHT|{value01.ToString(System.Globalization.CultureInfo.InvariantCulture)}");

    /// <summary>Llamar desde el reconocedor de voz (ver VoiceEffectSelector.cs) cuando el usuario de esta PC dice el nombre de un efecto. slot: 1=Reverb,2=Delay,3=Distortion,4=LowPass,5=Flanger.</summary>
    public void SelectEffectByVoice(int channel, int slot)
    {
        if (requireWindowOpenForVoiceSelection && !IsWindowOpen(channel))
        {
            Debug.LogWarning($"[CrossPC_KinectBridge] Seleccion de voz canal={channel} slot={slot} ignorada: la ventana de efectos no esta abierta.");
            return;
        }

        SendReliable($"SELECT_EFFECT|{channel}|{slot}");
        Debug.Log($"[CrossPC_KinectBridge] Efecto seleccionado por voz: canal={channel} slot={slot}");
    }

    /// <summary>Llamar desde TutorialCalibracionJugadorB cuando el Jugador B aprieta "JUGAR" al
    /// terminar su tutorial de poses/calibracion: le avisa a la PC A que ya esta listo.</summary>
    public void AvisarJugadorBListo()
    {
        SendReliable("JUGADOR_B_LISTO");
    }

    private void SendReliable(string message)
    {
        Debug.Log($"[CrossPC_KinectBridge] Enviando (x{Mathf.Max(1, redundantSends)}): {message}");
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
            Debug.LogWarning($"[CrossPC_KinectBridge] No se pudo enviar '{message}' a {remoteIP}:{remotePort}: {e.Message}");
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
