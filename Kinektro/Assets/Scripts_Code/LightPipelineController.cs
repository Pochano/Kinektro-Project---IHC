using System.Collections.Generic;
using UnityEngine;

// Orquesta el "pipeline de luces": una secuencia estatica de cues (LightPipelineChart)
// que avanza cada vez que el Jugador B (Kinect) acierta una pose. Ese acierto ya viaja
// como feedback cross-PC hasta el Jugador A (CrossPC_OculusBridge.PoseAcertada); este
// componente escucha ese mismo evento y le indica a las luces "Spot Kinect" (via
// LightPipelineFixture) que ejecuten el siguiente cue del chart.
[DisallowMultipleComponent]
public sealed class LightPipelineController : MonoBehaviour
{
    [Tooltip("Puente VR/DJ (PC A). Si se deja vacio, se busca en este mismo objeto.")]
    [SerializeField] private CrossPC_OculusBridge puente;

    [Tooltip("Contenedor con todas las luces 'Spot Kinect' como hijos, en el orden que define su indice (0, 1, 2...). Si se deja vacio, se busca un objeto llamado 'Luces' en la escena.")]
    [SerializeField] private Transform contenedorLuces;

    [Tooltip("Pipeline de luces activo. Tambien se puede asignar en tiempo de ejecucion con ActivarChart().")]
    [SerializeField] private LightPipelineChart activeChart;

    private LightPipelineFixture[] fixtures = System.Array.Empty<LightPipelineFixture>();
    private int cueIndex;
    private bool pipelineActivo;

    private void Awake()
    {
        if (puente == null) puente = GetComponent<CrossPC_OculusBridge>();

        if (contenedorLuces == null)
        {
            var go = GameObject.Find("Luces");
            if (go != null) contenedorLuces = go.transform;
        }

        if (contenedorLuces != null)
            fixtures = contenedorLuces.GetComponentsInChildren<LightPipelineFixture>(true);

        if (activeChart != null) ActivarChart(activeChart);
    }

    private void OnEnable()
    {
        if (puente != null) puente.PoseAcertada += AvanzarCue;
    }

    private void OnDisable()
    {
        if (puente != null) puente.PoseAcertada -= AvanzarCue;
        DetenerPipeline();
    }

    public void ActivarChart(LightPipelineChart chart)
    {
        activeChart = chart;
        cueIndex = 0;
        pipelineActivo = activeChart != null && activeChart.cues != null && activeChart.cues.Count > 0;
    }

    public void DetenerPipeline()
    {
        pipelineActivo = false;
        foreach (var f in fixtures)
        {
            if (f != null) f.LiberarControlPipeline();
        }
    }

    private readonly List<int> indicesDisponibles = new List<int>();

    private void AvanzarCue()
    {
        if (!pipelineActivo || fixtures.Length == 0) return;

        if (activeChart.modoAleatorio)
        {
            DispararCuesAleatorios();
            return;
        }

        LightCueNode cue = activeChart.cues[cueIndex];
        AplicarCue(cue);

        cueIndex++;
        if (cueIndex >= activeChart.cues.Count)
        {
            if (activeChart.loopAlTerminar) cueIndex = 0;
            else pipelineActivo = false;
        }
    }

    // Modo aleatorio: elige un grupo al azar de luces (sin repetir) y a cada una
    // le aplica su propia accion y color al azar, de forma independiente, para que
    // no todas reaccionen igual (unas giran, unas quedan de un color, otras de otro).
    private void DispararCuesAleatorios()
    {
        int minLuces = Mathf.Clamp(activeChart.minLucesPorCue, 0, fixtures.Length);
        int maxLuces = Mathf.Clamp(activeChart.maxLucesPorCue, minLuces, fixtures.Length);
        int cantidad = Random.Range(minLuces, maxLuces + 1);

        indicesDisponibles.Clear();
        for (int i = 0; i < fixtures.Length; i++) indicesDisponibles.Add(i);

        for (int n = 0; n < cantidad && indicesDisponibles.Count > 0; n++)
        {
            int pos = Random.Range(0, indicesDisponibles.Count);
            int indice = indicesDisponibles[pos];
            indicesDisponibles.RemoveAt(pos);

            if (fixtures[indice] == null) continue;
            fixtures[indice].AplicarCue(GenerarCueAleatorio());
        }
    }

    private LightCueNode GenerarCueAleatorio()
    {
        var acciones = activeChart.accionesAleatorias;
        var paleta = activeChart.colorPalette;

        return new LightCueNode
        {
            accion = (acciones != null && acciones.Count > 0)
                ? acciones[Random.Range(0, acciones.Count)]
                : LightCueAction.Flash,
            color = (paleta != null && paleta.Count > 0)
                ? paleta[Random.Range(0, paleta.Count)]
                : Color.white,
            intensidad = Random.Range(activeChart.minIntensidad, activeChart.maxIntensidad),
            anguloObjetivo = Random.Range(activeChart.minAngulo, activeChart.maxAngulo),
            duracion = Random.Range(activeChart.minDuracion, activeChart.maxDuracion),
        };
    }

    private void AplicarCue(LightCueNode cue)
    {
        if (cue.targetLightIndices == null || cue.targetLightIndices.Count == 0)
        {
            foreach (var f in fixtures)
            {
                if (f != null) f.AplicarCue(cue);
            }
            return;
        }

        foreach (int indice in cue.targetLightIndices)
        {
            if (indice >= 0 && indice < fixtures.Length && fixtures[indice] != null)
                fixtures[indice].AplicarCue(cue);
        }
    }
}
