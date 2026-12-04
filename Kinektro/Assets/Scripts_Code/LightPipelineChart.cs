using UnityEngine;
using System.Collections.Generic;

public enum LightCueAction
{
    Encender,
    Apagar,
    Mover,
    Flash,
}

[System.Serializable]
public class LightCueNode
{
    [Tooltip("Indices de las luces 'Spot Kinect' que afecta este cue (segun el orden en el contenedor 'Luces'). Vacio = afecta a todas las luces.")]
    public List<int> targetLightIndices = new List<int>();

    [Tooltip("Accion que ejecutan las luces indicadas en este cue.")]
    public LightCueAction accion = LightCueAction.Flash;

    [Tooltip("Color usado por Encender y Flash.")]
    public Color color = new Color32(117, 204, 212, 255);

    [Tooltip("Intensidad objetivo (Encender) o intensidad extra sobre la base (Flash).")]
    public float intensidad = 1.5f;

    [Tooltip("Angulo objetivo en grados para la accion Mover (barrido local del pivote de la luz).")]
    public float anguloObjetivo = 30f;

    [Tooltip("Duracion en segundos de la transicion/animacion de este cue.")]
    [Min(0.05f)] public float duracion = 0.7f;
}

[CreateAssetMenu(fileName = "NewLightPipeline", menuName = "Kinektro/Light Pipeline Chart")]
public class LightPipelineChart : ScriptableObject
{
    [Tooltip("Nombre de referencia. Idealmente el mismo trackName del DJPipelineChart asociado.")]
    public string trackName;

    [Header("Modo aleatorio (variado por luz)")]
    [Tooltip("Si esta activo, en cada acierto se elige un grupo al azar de luces y CADA UNA recibe su propia accion y color al azar (no todas iguales). Si esta apagado, se usa la secuencia fija de 'cues' de abajo.")]
    public bool modoAleatorio = true;

    [Tooltip("Cantidad minima y maxima de luces que reaccionan en cada acierto (se elige un numero al azar entre estos dos, sin repetir luces).")]
    [Min(0)] public int minLucesPorCue = 3;
    [Min(0)] public int maxLucesPorCue = 7;

    [Tooltip("Acciones posibles para el modo aleatorio. Cada luz elegida sortea una de esta lista de forma independiente.")]
    public List<LightCueAction> accionesAleatorias = new List<LightCueAction>
    {
        LightCueAction.Flash,
        LightCueAction.Mover,
        LightCueAction.Encender,
    };

    [Tooltip("Paleta de colores. Cada luz elegida sortea uno de estos colores de forma independiente.")]
    public List<Color> colorPalette = new List<Color>
    {
        new Color32(117, 204, 212, 255), // celeste
        new Color32(242, 80, 131, 255),  // rosa
        new Color32(242, 194, 52, 255),  // dorado
        new Color32(86, 186, 110, 255),  // verde
        new Color32(167, 103, 236, 255), // violeta
        new Color32(255, 255, 255, 255), // blanco
    };

    [Tooltip("Rango de intensidad al azar (Encender/Flash).")]
    public float minIntensidad = 1f;
    public float maxIntensidad = 1.8f;

    [Tooltip("Rango de angulo al azar en grados (Mover).")]
    public float minAngulo = -35f;
    public float maxAngulo = 35f;

    [Tooltip("Rango de duracion al azar en segundos de la animacion.")]
    public float minDuracion = 0.5f;
    public float maxDuracion = 1.1f;

    [Header("Modo fijo (secuencia estatica)")]
    [Tooltip("Secuencia fija de cues de luces, usada solo si 'modoAleatorio' esta apagado. Se dispara un cue cada vez que el Jugador B acierta una pose del Kinect (feedback cross-PC).")]
    public List<LightCueNode> cues = new List<LightCueNode>();

    [Tooltip("Si se acaban los cues antes de que termine la ronda, reiniciar desde el primero.")]
    public bool loopAlTerminar = true;
}
