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
}