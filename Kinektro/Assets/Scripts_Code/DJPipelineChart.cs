using UnityEngine;
using UnityEngine.Serialization;
using System.Collections.Generic;

public enum DJControlTarget
{
    None,
    // --- CANAL 1 ---
    VolFader_Ch1,
    TempoFader_Ch1,
    Gain_Ch1,
    EqLow_Ch1,
    EqMid_Ch1,
    EqHigh_Ch1,
    PlayButton_Ch1,
    CueButton_Ch1,
    LoopToggle_Ch1,
    ResetTempo_Ch1,
    LoadVinyl_Ch1,

    // --- CANAL 2 ---
    VolFader_Ch2,
    TempoFader_Ch2,
    Gain_Ch2,
    EqLow_Ch2,
    EqMid_Ch2,
    EqHigh_Ch2,
    PlayButton_Ch2,
    CueButton_Ch2,
    LoopToggle_Ch2,
    ResetTempo_Ch2,
    LoadVinyl_Ch2,

    // --- GLOBAL ---
    Crossfader
}

public static class DJPipelineRules
{
    public const int MaxControlLevel = 10;
    public const int PointsPerPose = 100;
    internal const int PointsPerComboStep = 100;

    internal static bool SuperaUmbralDeResultado(int puntosDj, int notas, int posesLogradas, int posesAsignadas)
    {
        long maximoDj = PointsPerComboStep * (long)notas * (notas + 1L) / 2;
        long maximo = maximoDj + PointsPerPose * (long)posesAsignadas;
        long total = puntosDj + PointsPerPose * (long)posesLogradas;
        // ComparaciÃ³n exacta con 45 %, sin redondear el resultado mostrado.
        return maximo > 0 && total * 100 > maximo * 45;
    }

    public static int ControlLevel(float normalizedValue) =>
        Mathf.RoundToInt(Mathf.Clamp01(normalizedValue) * MaxControlLevel);

    public static float ControlProximity(int currentLevel, int targetLevel) =>
        1f - Mathf.Clamp01(Mathf.Abs(currentLevel - targetLevel) / (float)MaxControlLevel);

    internal static bool EsVinilo(DJControlTarget control) =>
        control == DJControlTarget.LoadVinyl_Ch1 || control == DJControlTarget.LoadVinyl_Ch2;

    internal static int Canal(DJControlTarget control) =>
        control >= DJControlTarget.VolFader_Ch2 && control <= DJControlTarget.LoadVinyl_Ch2 ? 2 : 1;

    public static bool IsDiscrete(DJControlTarget control)
    {
        switch (control)
        {
            case DJControlTarget.PlayButton_Ch1:
            case DJControlTarget.CueButton_Ch1:
            case DJControlTarget.LoopToggle_Ch1:
            case DJControlTarget.ResetTempo_Ch1:
            case DJControlTarget.LoadVinyl_Ch1:
            case DJControlTarget.PlayButton_Ch2:
            case DJControlTarget.CueButton_Ch2:
            case DJControlTarget.LoopToggle_Ch2:
            case DJControlTarget.ResetTempo_Ch2:
            case DJControlTarget.LoadVinyl_Ch2:
                return true;
            default:
                return false;
        }
    }

    public static string TeamScore(int djScore, int posesDone, int posesAssigned) =>
        $"Puntos DJ: {djScore}\nPuntos Kinect: {posesDone * PointsPerPose} ({posesDone}/{posesAssigned} poses)\nTotal del equipo: {djScore + posesDone * PointsPerPose}";
}

public enum PipelineLoopStep { None, In, Out, Exit }

[System.Serializable]
public class PipelineNode
{
    [Tooltip("Tiempo en segundos del audio donde se evalúa la acción")]
    public float targetTime;

    [Tooltip("Control que el jugador debe manipular")]
    public DJControlTarget targetControl;

    [Tooltip("Nivel de 0 a 10 para perillas y faders. Los botones y vinilos solo requieren una acción.")]
    [Range(0, DJPipelineRules.MaxControlLevel)]
    public int targetLevel = 5;

    [Tooltip("Margen de error en niveles (ej. 1 = acepta ±1 nivel)")]
    [Range(0, 3)]
    public int levelTolerance = 1;

    [Tooltip("Ventana de tiempo en segundos (ej. 0.5s)")]
    public float timeWindow = 0.5f;

    [FormerlySerializedAs("tutorialLoopStep")]
    [Tooltip("Fase de la nota Loop dentro de la secuencia IN, OUT y FIN.")]
    public PipelineLoopStep loopStep;

    [Tooltip("Luces al acertar la pose de esta nota. Vacio usa la rotacion automatica.")]
    public ConfiguracionLuces configuracionLuces;

    [Header("Pipeline oficial")]
    [Min(0f)] public float toleranciaAntes = 0.15f;
    public CargaViniloPipeline vinilo;
    public List<PasoKinectPipeline> pasosKinect = new List<PasoKinectPipeline>();

    internal float InicioVentanaOficial => Mathf.Max(0f, targetTime -
        (DJPipelineRules.EsVinilo(targetControl) && vinilo != null ? vinilo.anticipacion : toleranciaAntes));
    internal float FinVentana => targetTime + timeWindow;

    [HideInInspector] public bool isSpawned = false;
    [HideInInspector] public bool isEvaluated = false;

    // Estado en tiempo de ejecucion (no se guarda en el asset): si ya se prendio el
    // resaltado del control fisico para este nodo, para no reencenderlo en cada frame.
    [System.NonSerialized] public bool resaltadoActivado = false;
}

[CreateAssetMenu(fileName = "NewPipelineChart", menuName = "Kinektro/Pipeline Chart")]
public class DJPipelineChart : ScriptableObject
{
    public string trackName;

    [Tooltip("Usa la lÃ­nea de tiempo continua, la carga programada de vinilos y los pasos Kinect por nota.")]
    public bool pipelineOficial;

    [Tooltip("Evento FMOD de la pista para la que se hizo el chart. Se puede dejar vacio para usar la pista del deck.")]
    public FMODUnity.EventReference referenceEvent;

    [Tooltip("Canal que aporta el reloj FMOD. Se reinicia su pista al comenzar el chart.")]
    [Range(1, 2)] public int referenceChannel = 2;

    [Tooltip("Protege la reproducción de la pista de referencia contra pausas y saltos.")]
    public bool lockReferenceTransport;

    [Tooltip("Permite ajustar el tempo de la pista sin desbloquear el transporte.")]
    public bool allowReferenceTempo;

    [Tooltip("Final de la ronda en segundos de FMOD. Cero termina al resolver la última nota.")]
    [Min(0f)] public float roundEndTime;

    public List<PipelineNode> nodes = new List<PipelineNode>();

    public string ValidarOficial()
    {
        if (nodes == null || nodes.Count == 0) return "AÃ±ade la primera nota de colocar vinilo.";
        if (nodes[0] == null || !DJPipelineRules.EsVinilo(nodes[0].targetControl))
            return "La primera nota debe ser Colocar vinilo en uno de los canales.";

        float tiempoAnterior = 0f;
        float finViniloAnterior = -1f;
        for (int i = 0; i < nodes.Count; i++)
        {
            PipelineNode nota = nodes[i];
            string aviso = $"Nota {i + 1}";
            if (nota == null || nota.targetControl == DJControlTarget.None) return $"{aviso}. Selecciona un control.";
            if (nota.targetTime < tiempoAnterior || nota.timeWindow <= 0f ||
                (roundEndTime > 0f && nota.FinVentana > roundEndTime))
                return $"{aviso}. Revisa el orden, la ventana y el final de la ronda.";
            tiempoAnterior = nota.targetTime;

            if (DJPipelineRules.EsVinilo(nota.targetControl))
            {
                if (nota.vinilo?.cancion == null || nota.vinilo.cancion.fmodAudioEvent.IsNull)
                    return $"{aviso}. Selecciona un vinilo con evento FMOD.";
                if (nota.InicioVentanaOficial < finViniloAnterior)
                    return $"{aviso}. Dos notas de vinilo usan Base_3 al mismo tiempo.";
                if (roundEndTime > 0f && nota.vinilo.entradaEnMezcla >= roundEndTime)
                    return $"{aviso}. La entrada debe ocurrir antes del final de la ronda.";
                finViniloAnterior = nota.FinVentana;
            }

            if (nota.pasosKinect == null) continue;
            foreach (PasoKinectPipeline paso in nota.pasosKinect)
            {
                if (paso == null || !PasoKinectPipeline.CampoValido(paso.pose) ||
                    paso.esperaAntes < 0f || paso.esperaAntes > 30f || paso.ventana < 0.25f || paso.ventana > 30f ||
                    (paso.luzAlAcertar != null && !PasoKinectPipeline.CampoValido(paso.luzAlAcertar.clave)) ||
                    (paso.efectoAlAcertar != EfectoPose.None && (paso.canalEfecto < 1 || paso.canalEfecto > 2 ||
                        paso.duracionEfecto < 0.25f || paso.duracionEfecto > 10f)))
                    return $"{aviso}. Revisa la pose, sus tiempos y el retorno.";
            }
        }

        return null;
    }
}