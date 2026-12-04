using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;

// Tutorial de bienvenida y calibracion para el Jugador B (Kinect), pensado para que lo
// use el jugador DE VERDAD antes de empezar a jugar - a diferencia de PoseMapperUI (que
// es una herramienta de DEBUG para el desarrollador: botones de grabar/eliminar poses,
// combobox, etc., y que se muestra/oculta con la tecla M), esta pantalla no tiene ningun
// control tecnico. Arranca sola al correr la escena mostrando un menu con dos opciones:
// "INICIAR TUTORIAL" (el flujo de calibracion de abajo) o "START" (saltarselo directo).
// Si elige el tutorial, va mostrando una por una las 10 poses que existen, le pide al
// jugador que las haga, y en cada una captura una muestra
// de SUS angulos para calibrar el reconocimiento a su propio cuerpo (se guarda como una
// variante mas en poses.json, ver PoseLibrary.AgregarMuestra - el mismo mecanismo que ya
// usaba el boton "AGREGAR COMO VARIANTE" de PoseMapperUI). Al terminar las 10 poses,
// ademas calcula la calibracion afin de 2 puntos (neutro/extremo) que ya hacia
// PoseMapperUI, y termina con un boton "JUGAR" que el jugador aprieta cuando esta listo:
// eso le avisa a la PC A (CrossPC_KinectBridge.AvisarJugadorBListo) y pasa a la pantalla
// de "esperando a que el Jugador A presione Play" de siempre.
//
// Todo el Canvas se arma por codigo en Awake(), igual que el resto de las pantallas de
// este proyecto - alcanza con un GameObject vacio con este script y el Source Provider
// asignado en el Inspector.
public class TutorialCalibracionJugadorB : MonoBehaviour
{
    [Header("Fuente de datos")]
    public KinectSourceProvider sourceProvider;
    private IJointDataSource dataSource;

    [Header("Timing de cada pose")]
    [Tooltip("Segundos que se le muestra la pose al jugador antes de empezar a capturarla (para que le de tiempo a acomodarse).")]
    public float segundosDePreparacion = 3f;
    [Tooltip("Cuanto tiempo se promedian los angulos para la captura de calibracion (filtra temblor de un solo frame), igual que en PoseMapperUI.")]
    public float ventanaCapturaSegundos = 0.5f;
    [Tooltip("Cuanto se muestra la confirmacion de '¡Captado!' antes de pasar a la siguiente pose.")]
    public float segundosDeConfirmacion = 0.8f;

    [Header("Calibracion afin (2 puntos, igual que PoseMapperUI)")]
    [Tooltip("De las poses del tutorial, cual se usa como referencia 'neutral' para la calibracion afin.")]
    public string nombrePoseCalibNeutral = "neutro";
    [Tooltip("De las poses del tutorial, cual se usa como referencia 'extrema' para la calibracion afin.")]
    public string nombrePoseCalibExtrema = "BrazosArriba";

    // Las 10 poses del tutorial, en el orden en que se muestran - mismo conjunto que
    // CrossPC_KinectBridge.posesDePrueba (modo de prueba), para que el jugador se
    // familiarice con el mismo vocabulario que despues le va a pedir el pipeline real.
    // "neutro" va primera a proposito: es la pose de referencia mas facil de mantener
    // quieta, y conviene capturarla con el jugador todavia fresco/sin cansarse.
    private static readonly string[] PosesDelTutorial =
    {
        "neutro", "BrazosArriba", "DerechaArriba", "IzquierdaArriba",
        "RodillaDerechaArriba", "RodillaIzquierdaArriba",
        "BrazosArribaDerecha", "BrazosArribaIzquierda",
        "BrazoRodillaDerecha", "BrazoRodillaIzquierda",
    };

    // Mismo texto amigable que usa CrossPC_KinectBridge.NombresAmigablesPose (privado ahi,
    // asi que se duplica aca - si agregas una pose nueva, agregala en los dos lugares).
    private static readonly Dictionary<string, string> NombresAmigables = new Dictionary<string, string>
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

    // --- UI (armada en Awake) ---
    private GameObject canvasGO;
    private Text textoProgreso;
    private Text textoTitulo;
    private Text textoInstruccion;
    private Image iconoPose;
    private SpriteLoopAnimator animadorIcono;
    private GameObject panelFinal;
    private Button botonJugar;
    private Button botonVolverFinal;
    private GameObject panelMenuInicial;
    private Button botonIniciarTutorial;
    private Button botonStart;
    private Button botonCapturarPoses;

    // Esqueleto en vivo, chico, abajo a la izquierda: para que el jugador vea en todo
    // momento los movimientos que esta haciendo mientras sigue el menu/tutorial (no
    // solo el icono estatico de la pose pedida).
    private SkeletonOverlay2D esqueletoMini;

    private readonly Dictionary<string, Sprite> cacheSpritesPose = new Dictionary<string, Sprite>();
    private readonly Dictionary<string, Sprite[]> cacheCuadrosPose = new Dictionary<string, Sprite[]>();

    private CrossPC_KinectBridge kinectBridge;
    private PoseMapperUI mapperUI;
    private PoseIdentifier poseIdentifier;
    private KinektroGameScene flow;

    [Header("Seleccion por gesto (brazo levantado)")]
    [Tooltip("Pose reconocida para seleccionar el boton de la derecha (brazo derecho levantado).")]
    public string poseBotonDerecho = "DerechaArriba";
    [Tooltip("Pose reconocida para seleccionar el boton de la izquierda (brazo izquierdo levantado).")]
    public string poseBotonIzquierdo = "IzquierdaArriba";
    [Tooltip("Cuanto tiempo hay que mantener el brazo levantado para que cuente como seleccion del boton de ese lado.")]
    public float segundosParaSeleccionarConGesto = 1f;
    [Tooltip("Margen de gracia: si se deja de reconocer la pose por menos que esto, no se reinicia el progreso (el Kinect solo re-identifica cada ~0.3s y puede fallar una vez por ruido). Si pasa mas que esto sin reconocerla, recien ahi se cancela la seleccion.")]
    public float graciaPerdidaGesto = 0.6f;
    [Tooltip("Tolerancia (en desvios estandar) para reconocer el gesto de brazo levantado en ESTE menu. Es mas permisiva que la deteccion de poses normal (PoseIdentifier) a proposito: esta pantalla se ve ANTES de que el jugador haga el tutorial, osea antes de que exista cualquier calibracion (CalibracionJugador.Calibrada recien queda en true al terminar el tutorial) - comparar sin calibrar contra la tolerancia estricta de siempre obligaba a levantar el brazo de forma exagerada.")]
    public float toleranciaGestoMenu = 4.5f;
    [Tooltip("Cada cuanto se vuelve a leer la pose actual para este gesto (no hace falta que sea cada frame).")]
    public float intervaloMuestraGesto = 0.15f;

    private Coroutine seleccionGestoCoroutine;
    private PoseMatching.PerfilPose perfilGestoDerecho;
    private PoseMatching.PerfilPose perfilGestoIzquierdo;
    private PoseMatching.PerfilPose perfilGestoNeutro;

    void Awake()
    {
        flow = FindObjectOfType<KinektroGameScene>();
        ConstruirUI();
    }

    void Start()
    {
        if (sourceProvider != null) dataSource = sourceProvider.GetActiveSource();
        if (dataSource == null) Debug.LogError("[TutorialCalibracionJugadorB] No se pudo obtener una fuente de datos valida desde el SourceProvider - el tutorial va a seguir mostrandose pero sin poder calibrar nada.");

        if (esqueletoMini != null) esqueletoMini.SetDataSource(dataSource);

        kinectBridge = FindObjectOfType<CrossPC_KinectBridge>();
        mapperUI = FindObjectOfType<PoseMapperUI>();
        poseIdentifier = FindObjectOfType<PoseIdentifier>();

        // Esta pantalla reemplaza, para el jugador real, tanto a la de mapeo/debug
        // (PoseMapperUI, pensada para el desarrollador) como a la de "esperando al
        // Jugador A" (CrossPC_KinectBridge): mientras dura el menu/tutorial, ninguna
        // de las otras dos deberia verse.
        if (mapperUI != null) mapperUI.OcultarMapeo();
        if (kinectBridge != null) kinectBridge.OcultarPantallaJuego();

        MostrarMenuInicial();
    }

    private void MostrarMenuInicial()
    {
        panelMenuInicial.SetActive(true);
        IniciarSeleccionPorGesto(botonIniciarTutorial, botonStart);
    }

    // Llamado por el boton "INICIAR TUTORIAL" del menu inicial.
    private void OnClickIniciarTutorial()
    {
        DetenerSeleccionPorGesto();
        panelMenuInicial.SetActive(false);
        panelFinal.SetActive(false);

        textoProgreso.gameObject.SetActive(true);
        textoTitulo.gameObject.SetActive(true);
        textoInstruccion.gameObject.SetActive(true);
        // iconoPose se activa solo cuando haya un sprite real (ver MostrarYCalibrarPose).

        StartCoroutine(TutorialRoutine());
    }

    private IEnumerator TutorialRoutine()
    {
        var personaNeutral = new Dictionary<string, float>();
        var personaExtremo = new Dictionary<string, float>();
        bool huboNeutral = false;
        bool huboExtremo = false;

        for (int i = 0; i < PosesDelTutorial.Length; i++)
        {
            string pose = PosesDelTutorial[i];
            int numero = i + 1;

            Dictionary<string, float> capturado = null;
            yield return StartCoroutine(MostrarYCalibrarPose(pose, numero, PosesDelTutorial.Length, resultado => capturado = resultado));

            if (pose == nombrePoseCalibNeutral) { personaNeutral = capturado; huboNeutral = capturado != null && capturado.Count > 0; }
            if (pose == nombrePoseCalibExtrema) { personaExtremo = capturado; huboExtremo = capturado != null && capturado.Count > 0; }
        }

        // Calibracion afin de 2 puntos, igual que PoseMapperUI.CalibrarJugadorRoutine -
        // usa el perfil (promedio) YA ACTUALIZADO de la biblioteca como referencia, que
        // ahora incluye las muestras que este mismo jugador acaba de agregar.
        if (huboNeutral && huboExtremo)
        {
            var libreria = PoseLibrary.Cargar();
            var perfiles = PoseMatching.ConstruirPerfiles(libreria);
            var perfilNeutral = perfiles.FirstOrDefault(p => p.nombre == nombrePoseCalibNeutral);
            var perfilExtremo = perfiles.FirstOrDefault(p => p.nombre == nombrePoseCalibExtrema);

            if (perfilNeutral != null && perfilExtremo != null)
            {
                CalibracionJugador.Calibrar(personaNeutral, personaExtremo, perfilNeutral.promedios, perfilExtremo.promedios);
                Debug.Log("[TutorialCalibracionJugadorB] Calibracion afin (neutro/extremo) lista.");
            }
        }
        else
        {
            Debug.LogWarning("[TutorialCalibracionJugadorB] No se pudo calcular la calibracion afin (neutro/extremo) - revisa que nombrePoseCalibNeutral/nombrePoseCalibExtrema esten en PosesDelTutorial y que haya fuente de datos.");
        }

        // Las variantes nuevas se guardaron en poses.json durante el tutorial (una por
        // pose, ver MostrarYCalibrarPose) - hay que recargar la biblioteca en memoria del
        // PoseIdentifier para que el reconocimiento en vivo las tenga en cuenta ya mismo,
        // sin esperar a que se reinicie la escena.
        if (poseIdentifier != null) poseIdentifier.RecargarLibreria();

        MostrarPantallaFinal();
    }

    private IEnumerator MostrarYCalibrarPose(string pose, int numero, int total, System.Action<Dictionary<string, float>> onCapturado)
    {
        textoProgreso.text = $"POSE {numero} DE {total}";

        string nombreAmigable = NombresAmigables.TryGetValue(pose, out var n) ? n : pose.ToUpperInvariant();
        textoTitulo.text = nombreAmigable;

        Sprite[] cuadros = ObtenerCuadrosPose(pose);
        bool hayAnimacion = cuadros != null && cuadros.Length > 0;
        Sprite sprite = hayAnimacion ? cuadros[0] : ObtenerSpritePose(pose);
        iconoPose.sprite = sprite;
        iconoPose.gameObject.SetActive(sprite != null);
        animadorIcono?.SetCuadros(hayAnimacion ? cuadros : null);

        float restante = segundosDePreparacion;
        while (restante > 0f)
        {
            textoInstruccion.text = $"Preparate para hacer esta pose...  {Mathf.CeilToInt(restante)}";
            textoInstruccion.color = new Color(1f, 0.82f, 0.15f);
            restante -= Time.deltaTime;
            yield return null;
        }

        textoInstruccion.text = "¡MANTENÉ LA POSE! Calibrando...";
        textoInstruccion.color = new Color(1f, 0.25f, 0.2f);

        var resultado = new Dictionary<string, float>();

        if (dataSource != null)
        {
            var suma = new Dictionary<string, float>();
            var cuenta = new Dictionary<string, int>();
            float tiempoVentana = 0f;

            while (tiempoVentana < ventanaCapturaSegundos)
            {
                var angulos = JointAngleCalculator.CalcularAngulos(dataSource);
                foreach (var kv in angulos)
                {
                    if (!suma.ContainsKey(kv.Key)) { suma[kv.Key] = 0f; cuenta[kv.Key] = 0; }
                    suma[kv.Key] += kv.Value;
                    cuenta[kv.Key]++;
                }
                tiempoVentana += Time.deltaTime;
                yield return null;
            }

            foreach (var kv in suma) resultado[kv.Key] = kv.Value / cuenta[kv.Key];

            // Se guarda como UNA MUESTRA MAS de esta pose (no reemplaza las que ya
            // estaban grabadas por el desarrollador) - asi el reconocimiento de nearest-
            // neighbor (PoseMatching) suma este cuerpo en particular a la comparacion,
            // sin perder las plantillas originales.
            if (resultado.Count > 0)
            {
                var template = PoseTemplate.DesdeDiccionario(pose, resultado, 1);
                PoseLibrary.AgregarMuestra(template);
            }
        }

        onCapturado?.Invoke(resultado);

        textoInstruccion.text = "¡Captado!";
        textoInstruccion.color = new Color(0.3f, 1f, 0.45f);
        yield return new WaitForSeconds(segundosDeConfirmacion);
    }

    private Text tituloFinal;
    private Text subtituloFinal;

    private void MostrarPantallaFinal()
    {
        textoProgreso.gameObject.SetActive(false);
        textoTitulo.gameObject.SetActive(false);
        textoInstruccion.gameObject.SetActive(false);
        iconoPose.gameObject.SetActive(false);
        bool retry = KinektroSession.Role == KinektroRole.GamePc && !CalibracionJugador.Calibrada;
        tituloFinal.text = retry ? "CALIBRACIÓN INCOMPLETA" : "¡TUTORIAL COMPLETO!";
        subtituloFinal.text = retry
            ? "Comprueba que Kinect vea tu cuerpo entero."
            : "Ya aprendiste todas las poses y quedaste calibrado.";
        botonJugar.GetComponentInChildren<Text>().text = retry ? "REINTENTAR" : "EMPEZAR JUEGO";
        botonJugar.onClick.RemoveAllListeners();
        botonJugar.onClick.AddListener(retry ? OnClickIniciarTutorial : OnClickJugar);

        panelFinal.SetActive(true);
        IniciarSeleccionPorGesto(botonVolverFinal, botonJugar);
    }

    private void OnClickJugar()
    {
        DetenerSeleccionPorGesto();
        bool online = KinektroSession.Role == KinektroRole.GamePc;
        if (online && !CalibracionJugador.Calibrada)
        {
            OnClickIniciarTutorial();
            return;
        }

        if (kinectBridge == null)
        {
            Debug.LogWarning("[TutorialCalibracionJugadorB] No se encontro el puente de la partida.");
            return;
        }

        if (canvasGO != null) canvasGO.SetActive(false);
        kinectBridge.MostrarPantallaJuego();
        if (online) kinectBridge.SetPlayerCalibrated(true);
    }

    // Llamado por el boton de la izquierda del panel final: sale de la ronda y vuelve
    // al menu principal del juego (Escena_1), igual que el boton flotante "VOLVER AL MENU".
    private void OnClickVolverPrincipal()
    {
        DetenerSeleccionPorGesto();
        if (flow != null)
        {
            if (canvasGO != null) canvasGO.SetActive(false);
            flow.LeaveRound();
        }
        else
        {
            Debug.LogWarning("[TutorialCalibracionJugadorB] No se encontro KinektroGameScene en la escena.");
            VolverAMenu();
        }
    }

    // --- Seleccion de botones por gesto (brazo levantado), ademas del click normal ---

    private void IniciarSeleccionPorGesto(Button izquierdo, Button derecho)
    {
        DetenerSeleccionPorGesto();

        if (perfilGestoDerecho == null || perfilGestoIzquierdo == null || perfilGestoNeutro == null)
        {
            var perfiles = PoseMatching.ConstruirPerfiles(PoseLibrary.Cargar());
            perfilGestoDerecho = perfiles.FirstOrDefault(p => p.nombre == poseBotonDerecho);
            perfilGestoIzquierdo = perfiles.FirstOrDefault(p => p.nombre == poseBotonIzquierdo);
            perfilGestoNeutro = perfiles.FirstOrDefault(p => p.nombre == nombrePoseCalibNeutral);
        }

        seleccionGestoCoroutine = StartCoroutine(SeleccionPorGestoRoutine(izquierdo, derecho));
    }

    private void DetenerSeleccionPorGesto()
    {
        if (seleccionGestoCoroutine != null) StopCoroutine(seleccionGestoCoroutine);
        seleccionGestoCoroutine = null;
    }

    // Mientras el panel de botones este activo, si el jugador levanta el brazo derecho
    // (pose "DerechaArriba") selecciona el boton de la derecha, y si levanta el izquierdo
    // (pose "IzquierdaArriba") selecciona el de la izquierda - sin soltar el click normal,
    // que sigue funcionando igual. Hay que sostener la pose unos segundos para confirmar
    // (ver segundosParaSeleccionarConGesto), para no disparar el boton por accidente.
    private IEnumerator SeleccionPorGestoRoutine(Button izquierdo, Button derecho)
    {
        Color colorBaseIzquierdo = izquierdo != null ? izquierdo.GetComponent<Image>().color : Color.white;
        Color colorBaseDerecho = derecho != null ? derecho.GetComponent<Image>().color : Color.white;
        float retenido = 0f;
        float tiempoSinDeteccion = 0f;
        bool ladoDerecho = false;
        bool sosteniendo = false;
        float temporizadorMuestra = 0f;
        bool apuntaDerecho = false;
        bool apuntaIzquierdo = false;

        while (true)
        {
            temporizadorMuestra += Time.unscaledDeltaTime;
            if (temporizadorMuestra >= intervaloMuestraGesto)
            {
                temporizadorMuestra = 0f;
                var angulos = dataSource != null ? JointAngleCalculator.CalcularAngulos(dataSource) : null;

                float zNeutro = angulos != null && perfilGestoNeutro != null
                    ? PoseMatching.DistanciaNormalizadaMaxima(angulos, perfilGestoNeutro)
                    : float.MaxValue;
                float zDerecho = angulos != null && perfilGestoDerecho != null
                    ? PoseMatching.DistanciaNormalizadaMaxima(angulos, perfilGestoDerecho)
                    : float.MaxValue;
                float zIzquierdo = angulos != null && perfilGestoIzquierdo != null
                    ? PoseMatching.DistanciaNormalizadaMaxima(angulos, perfilGestoIzquierdo)
                    : float.MaxValue;

                // No alcanza con estar "cerca" de la pose del boton en terminos
                // absolutos: tambien tiene que estar mas cerca de esa pose que de
                // neutro, para no confundir estar parado normal con el brazo levantado.
                apuntaDerecho = zDerecho <= toleranciaGestoMenu && zDerecho < zNeutro &&
                    derecho != null && derecho.gameObject.activeInHierarchy && derecho.interactable;

                apuntaIzquierdo = zIzquierdo <= toleranciaGestoMenu && zIzquierdo < zNeutro &&
                    izquierdo != null && izquierdo.gameObject.activeInHierarchy && izquierdo.interactable;
            }

            if (apuntaDerecho || apuntaIzquierdo)
            {
                bool ahoraDerecho = apuntaDerecho;
                if (!sosteniendo || ahoraDerecho != ladoDerecho)
                {
                    // Recien se empieza a sostener este lado (primera deteccion, o se
                    // cambio de brazo): arranca el conteo de cero.
                    retenido = 0f;
                    ladoDerecho = ahoraDerecho;
                    sosteniendo = true;
                }
                retenido += Time.unscaledDeltaTime;
                tiempoSinDeteccion = 0f;
            }
            else if (sosteniendo)
            {
                // No se reconocio la pose en este instante, pero no cancelamos todavia:
                // esperamos graciaPerdidaGesto por si fue solo un fallo puntual del
                // reconocimiento y el brazo en realidad sigue levantado.
                tiempoSinDeteccion += Time.unscaledDeltaTime;
                if (tiempoSinDeteccion >= graciaPerdidaGesto)
                {
                    sosteniendo = false;
                    retenido = 0f;
                    tiempoSinDeteccion = 0f;
                }
            }

            Button objetivo = sosteniendo ? (ladoDerecho ? derecho : izquierdo) : null;

            if (objetivo != null)
            {
                Button otro = ladoDerecho ? izquierdo : derecho;
                float progreso = Mathf.Clamp01(retenido / Mathf.Max(0.05f, segundosParaSeleccionarConGesto));
                objetivo.GetComponent<Image>().color = Color.Lerp(ladoDerecho ? colorBaseDerecho : colorBaseIzquierdo, Color.white, progreso * 0.6f);
                if (otro != null) otro.GetComponent<Image>().color = ladoDerecho ? colorBaseIzquierdo : colorBaseDerecho;

                if (retenido >= segundosParaSeleccionarConGesto)
                {
                    if (izquierdo != null) izquierdo.GetComponent<Image>().color = colorBaseIzquierdo;
                    if (derecho != null) derecho.GetComponent<Image>().color = colorBaseDerecho;
                    seleccionGestoCoroutine = null;
                    objetivo.onClick.Invoke();
                    yield break;
                }
            }
            else
            {
                if (izquierdo != null) izquierdo.GetComponent<Image>().color = colorBaseIzquierdo;
                if (derecho != null) derecho.GetComponent<Image>().color = colorBaseDerecho;
            }

            yield return null;
        }
    }

    internal void OpenCalibrationForRematch()
    {
        canvasGO.SetActive(true);
        MostrarMenuInicial();
        OnClickIniciarTutorial();
    }

    // Llamado por el boton "CAPTURAR POSES" del menu inicial: abre la pantalla vieja de
    // captura/edicion de poses (PoseMapperUI), pensada para el desarrollador (grabar
    // poses nuevas, agregar variantes, calibrar). Esconde este menu mientras tanto;
    // PoseMapperUI tiene su propio boton "VOLVER AL MENU" para volver aca (VolverAMenu()).
    private void OnClickCapturarPoses()
    {
        DetenerSeleccionPorGesto();
        if (canvasGO != null) canvasGO.SetActive(false);
        if (kinectBridge != null) kinectBridge.OcultarPantallaJuego();

        if (mapperUI != null)
        {
            mapperUI.MostrarMapeo();
        }
        else
        {
            Debug.LogWarning("[TutorialCalibracionJugadorB] No se encontro un PoseMapperUI en la escena - no se pudo abrir la pantalla de captura de poses.");
            if (canvasGO != null) canvasGO.SetActive(true);
        }
    }

    // Vuelve a mostrar el menu inicial de este jugador, sin repetir el tutorial ni
    // avisarle nada a la PC A. Se usa desde dos lugares: PoseMapperUI (boton "VOLVER AL
    // MENU" al salir de la pantalla de captura/edicion de poses) y el boton flotante
    // "VOLVER AL MENU" de este mismo script, que puede tocarse en medio del tutorial -
    // por eso corta cualquier coroutine en curso (tutorial paso a paso, seleccion por
    // gesto) y oculta el panel final/los elementos del tutorial antes de volver.
    public void VolverAMenu()
    {
        StopAllCoroutines();
        seleccionGestoCoroutine = null;

        panelFinal.SetActive(false);
        textoProgreso.gameObject.SetActive(false);
        textoTitulo.gameObject.SetActive(false);
        textoInstruccion.gameObject.SetActive(false);
        iconoPose.gameObject.SetActive(false);

        if (canvasGO != null) canvasGO.SetActive(true);
        MostrarMenuInicial();
    }

    // --- Sprites/animaciones (mismo esquema de Resources que CrossPC_KinectBridge) ---

    private Sprite ObtenerSpritePose(string nombrePose)
    {
        if (cacheSpritesPose.TryGetValue(nombrePose, out var cacheado)) return cacheado;
        Sprite s = Resources.Load<Sprite>("PoseIcons/" + nombrePose);
        cacheSpritesPose[nombrePose] = s;
        return s;
    }

    private Sprite[] ObtenerCuadrosPose(string nombrePose)
    {
        if (cacheCuadrosPose.TryGetValue(nombrePose, out var cacheado)) return cacheado;
        Sprite[] cuadros = Resources.LoadAll<Sprite>("PoseIconsAnim/" + nombrePose).OrderBy(s => s.name).ToArray();
        cacheCuadrosPose[nombrePose] = cuadros;
        return cuadros;
    }

    // ---------------------------------------------------------------
    // Construccion de la UI por codigo
    // ---------------------------------------------------------------

    private Font ObtenerFuenteUI()
    {
        Font f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (f == null) f = Resources.GetBuiltinResource<Font>("Arial.ttf");
        return f;
    }

    private void AgregarContorno(Text texto)
    {
        var outline = texto.gameObject.AddComponent<Outline>();
        outline.effectColor = new Color(0f, 0f, 0f, 0.75f);
        outline.effectDistance = new Vector2(2.5f, -2.5f);
    }

    private void ConstruirUI()
    {
        if (FindObjectOfType<EventSystem>() == null)
        {
            new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
        }

        canvasGO = new GameObject("TutorialJugadorB_Canvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
        var canvas = canvasGO.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 500; // Por encima del prompt del pipeline (0) y del mapeo (0), por debajo del indicador de conexion (1000).
        var scaler = canvasGO.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        RectTransform canvasRT = canvasGO.GetComponent<RectTransform>();

        // Fondo opaco a pantalla completa - mientras dura el tutorial no se tiene que ver
        // la escena 3D de atras (la consola del Jugador A).
        var fondoGO = new GameObject("Fondo", typeof(RectTransform), typeof(Image));
        fondoGO.transform.SetParent(canvasRT, false);
        var fondoRT = fondoGO.GetComponent<RectTransform>();
        fondoRT.anchorMin = Vector2.zero;
        fondoRT.anchorMax = Vector2.one;
        fondoRT.offsetMin = Vector2.zero;
        fondoRT.offsetMax = Vector2.zero;
        fondoGO.GetComponent<Image>().color = new Color(0.05f, 0.05f, 0.09f, 1f);

        textoProgreso = CrearTexto(canvasRT, "TextoProgreso", "POSE 1 DE 10", 32, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Vector2(0.5f, 1f), new Vector2(0f, -70f), new Vector2(900f, 60f), new Color(0.6f, 0.75f, 1f));

        textoTitulo = CrearTexto(canvasRT, "TextoTitulo", "", 56, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Vector2(0.5f, 0.5f), new Vector2(0f, -310f), new Vector2(1700f, 100f), new Color(1f, 0.95f, 0.3f));

        var iconoGO = new GameObject("IconoPose", typeof(RectTransform), typeof(Image));
        iconoGO.transform.SetParent(canvasRT, false);
        var iconoRT = iconoGO.GetComponent<RectTransform>();
        iconoRT.anchorMin = new Vector2(0.5f, 0.5f);
        iconoRT.anchorMax = new Vector2(0.5f, 0.5f);
        iconoRT.pivot = new Vector2(0.5f, 0.5f);
        iconoRT.anchoredPosition = new Vector2(0f, 40f);
        iconoRT.sizeDelta = new Vector2(560f, 560f);
        iconoPose = iconoGO.GetComponent<Image>();
        iconoPose.preserveAspect = true;
        iconoPose.raycastTarget = false;
        animadorIcono = iconoGO.AddComponent<SpriteLoopAnimator>();
        animadorIcono.cuadrosPorSegundo = 12f;

        textoInstruccion = CrearTexto(canvasRT, "TextoInstruccion", "", 44, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Vector2(0.5f, 0f), new Vector2(0f, 70f), new Vector2(1700f, 100f), new Color(0.85f, 0.85f, 0.9f));

        AgregarContorno(textoTitulo);
        AgregarContorno(textoInstruccion);

        // Esqueleto en vivo, chico, abajo a la izquierda: para que el jugador vea en
        // tiempo real los movimientos que esta haciendo (no solo el icono estatico de
        // la pose pedida). Usa la misma fuente de datos (Kinect real o mock) que el
        // resto de esta pantalla - ver SetDataSource en Start().
        var panelEsqueletoMiniGO = new GameObject("PanelEsqueletoMini", typeof(RectTransform), typeof(Image));
        panelEsqueletoMiniGO.transform.SetParent(canvasRT, false);
        var panelEsqueletoMiniRT = panelEsqueletoMiniGO.GetComponent<RectTransform>();
        panelEsqueletoMiniRT.anchorMin = new Vector2(0f, 0f);
        panelEsqueletoMiniRT.anchorMax = new Vector2(0f, 0f);
        panelEsqueletoMiniRT.pivot = new Vector2(0f, 0f);
        panelEsqueletoMiniRT.anchoredPosition = new Vector2(20f, 20f);
        panelEsqueletoMiniRT.sizeDelta = new Vector2(300f, 300f);
        panelEsqueletoMiniGO.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.35f);
        esqueletoMini = panelEsqueletoMiniGO.AddComponent<SkeletonOverlay2D>();
        esqueletoMini.Inicializar(panelEsqueletoMiniRT);

        // --- Panel final: "tutorial completo" + boton JUGAR (arranca oculto) ---
        panelFinal = new GameObject("PanelFinal", typeof(RectTransform));
        panelFinal.transform.SetParent(canvasRT, false);
        var panelFinalRT = panelFinal.GetComponent<RectTransform>();
        panelFinalRT.anchorMin = Vector2.zero;
        panelFinalRT.anchorMax = Vector2.one;
        panelFinalRT.offsetMin = Vector2.zero;
        panelFinalRT.offsetMax = Vector2.zero;

        tituloFinal = CrearTexto(panelFinalRT, "TituloFinal", "¡TUTORIAL COMPLETO!", 64, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Vector2(0.5f, 0.5f), new Vector2(0f, 120f), new Vector2(1700f, 100f), new Color(0.3f, 1f, 0.45f));

        subtituloFinal = CrearTexto(panelFinalRT, "SubtituloFinal", "Ya aprendiste todas las poses y quedaste calibrado.", 30, FontStyle.Italic, TextAnchor.MiddleCenter,
            new Vector2(0.5f, 0.5f), new Vector2(0f, 40f), new Vector2(1500f, 60f), new Color(0.75f, 0.8f, 0.9f));

        CrearTexto(panelFinalRT, "HintGestoFinal", "Toca un boton, o levanta el brazo izquierdo o derecho para elegirlo.", 22, FontStyle.Italic, TextAnchor.MiddleCenter,
            new Vector2(0.5f, 0.5f), new Vector2(0f, -20f), new Vector2(1500f, 50f), new Color(0.55f, 0.6f, 0.65f));

        botonVolverFinal = CrearBoton(panelFinalRT, "BotonVolverFinal", "VOLVER A PANTALLA PRINCIPAL", new Vector2(0.5f, 0.5f), new Vector2(-260f, -100f), new Vector2(460f, 100f), new Color(0.55f, 0.25f, 0.25f));
        botonVolverFinal.onClick.AddListener(OnClickVolverPrincipal);

        botonJugar = CrearBoton(panelFinalRT, "BotonJugar", "JUGAR", new Vector2(0.5f, 0.5f), new Vector2(260f, -100f), new Vector2(460f, 100f), new Color(0.2f, 0.65f, 0.3f));

        panelFinal.SetActive(false);

        // --- Menu inicial: elegir entre hacer el tutorial completo o saltarlo directo
        // a jugar (boton START). Es lo primero que ve el Jugador B, antes que nada mas. ---
        panelMenuInicial = new GameObject("PanelMenuInicial", typeof(RectTransform));
        panelMenuInicial.transform.SetParent(canvasRT, false);
        var panelMenuRT = panelMenuInicial.GetComponent<RectTransform>();
        panelMenuRT.anchorMin = Vector2.zero;
        panelMenuRT.anchorMax = Vector2.one;
        panelMenuRT.offsetMin = Vector2.zero;
        panelMenuRT.offsetMax = Vector2.zero;

        CrearTexto(panelMenuRT, "TituloMenu", "JUGADOR B", 64, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Vector2(0.5f, 0.5f), new Vector2(0f, 160f), new Vector2(1700f, 100f), new Color(1f, 0.95f, 0.3f));

        CrearTexto(panelMenuRT, "SubtituloMenu", "¿Queres hacer el tutorial de calibracion antes de jugar?", 30, FontStyle.Italic, TextAnchor.MiddleCenter,
            new Vector2(0.5f, 0.5f), new Vector2(0f, 70f), new Vector2(1500f, 60f), new Color(0.75f, 0.8f, 0.9f));

        CrearTexto(panelMenuRT, "HintGestoMenu", "Toca un boton, o levanta el brazo izquierdo o derecho para elegirlo.", 22, FontStyle.Italic, TextAnchor.MiddleCenter,
            new Vector2(0.5f, 0.5f), new Vector2(0f, 10f), new Vector2(1500f, 50f), new Color(0.55f, 0.6f, 0.65f));

        botonIniciarTutorial = CrearBoton(panelMenuRT, "BotonIniciarTutorial", "INICIAR TUTORIAL", new Vector2(0.5f, 0.5f), new Vector2(-260f, -80f), new Vector2(460f, 100f), new Color(0.2f, 0.65f, 0.3f));
        botonIniciarTutorial.onClick.AddListener(OnClickIniciarTutorial);

        // El tutorial independiente puede saltar a la practica de poses.
        botonStart = CrearBoton(panelMenuRT, "BotonStart", "START", new Vector2(0.5f, 0.5f), new Vector2(260f, -80f), new Vector2(460f, 100f), new Color(0.25f, 0.45f, 0.8f));
        botonStart.onClick.AddListener(OnClickJugar);

        // Boton extra, para el desarrollador: abre la pantalla vieja de captura/edicion
        // de poses (PoseMapperUI) en vez de arrancar a jugar. No es para el jugador final,
        // pero no hay forma de distinguir usuarios asi que queda a la vista en el menu.
        botonCapturarPoses = CrearBoton(panelMenuRT, "BotonCapturarPoses", "CAPTURAR POSES", new Vector2(0.5f, 0.5f), new Vector2(0f, -230f), new Vector2(340f, 55f), new Color(0.3f, 0.3f, 0.35f));
        botonCapturarPoses.onClick.AddListener(OnClickCapturarPoses);

        if (flow != null)
        {
            var back = CrearBoton(canvasRT, "Volver al menu", "VOLVER AL MENÚ", new Vector2(1f, 1f),
                new Vector2(-210f, -105f), new Vector2(340f, 65f), new Color(0.19f, 0.31f, 0.55f));
            back.onClick.AddListener(VolverAMenu);
        }

        // Los elementos del ciclo de poses arrancan ocultos: no se tienen que ver detras
        // del menu inicial (recien se activan desde OnClickIniciarTutorial).
        textoProgreso.gameObject.SetActive(false);
        textoTitulo.gameObject.SetActive(false);
        textoInstruccion.gameObject.SetActive(false);
        iconoPose.gameObject.SetActive(false);
    }

    private Text CrearTexto(RectTransform padre, string nombre, string contenido, int tamano, FontStyle estilo, TextAnchor alineacion,
        Vector2 anclaCentro, Vector2 posicion, Vector2 tamanoRect, Color color)
    {
        var go = new GameObject(nombre, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(padre, false);
        var txt = go.GetComponent<Text>();
        txt.text = contenido;
        txt.font = ObtenerFuenteUI();
        txt.fontSize = tamano;
        txt.fontStyle = estilo;
        txt.alignment = alineacion;
        txt.color = color;
        txt.horizontalOverflow = HorizontalWrapMode.Wrap;
        txt.verticalOverflow = VerticalWrapMode.Overflow;
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = anclaCentro;
        rt.anchorMax = anclaCentro;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = posicion;
        rt.sizeDelta = tamanoRect;
        return txt;
    }

    private Button CrearBoton(RectTransform padre, string nombre, string texto, Vector2 anclaCentro, Vector2 posicion, Vector2 tamanoRect, Color color)
    {
        var go = new GameObject(nombre, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(padre, false);
        go.GetComponent<Image>().color = color;
        var rt = go.GetComponent<RectTransform>();
        rt.anchorMin = anclaCentro;
        rt.anchorMax = anclaCentro;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.anchoredPosition = posicion;
        rt.sizeDelta = tamanoRect;

        CrearTexto(rt, "Text", texto, 40, FontStyle.Bold, TextAnchor.MiddleCenter,
            new Vector2(0.5f, 0.5f), Vector2.zero, tamanoRect, Color.white);

        return go.GetComponent<Button>();
    }
}
