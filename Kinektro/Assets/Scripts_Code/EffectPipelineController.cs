using System.Collections;
using UnityEngine;

// Version para efectos de audio del mismo concepto que ControlLucesEscena aplica a las luces
// en la consola (FXSelector: 1=Reverb, 2=Delay, 3=Distortion, 4=LowPass, 5=Flanger). Cada
// vez que el Jugador B acierta una pose del Kinect (mismo evento PoseAcertada que ya usan
// las luces), se arma y activa un efecto al azar en el canal que realmente se esta
// escuchando (el canal de referencia del pipeline, ya que el crossfader queda forzado hacia
// ese lado durante la ronda cooperativa). El efecto se desactiva solo despues de un rato,
// para que se note como un "golpe" sincronizado con el acierto y no quede pegado.
[DisallowMultipleComponent]
public sealed class EffectPipelineController : MonoBehaviour
{
    [Tooltip("Puente VR/DJ (PC A). Si se deja vacio, se busca en este mismo objeto.")]
    [SerializeField] private CrossPC_OculusBridge puente;

    [Tooltip("Cuanto dura activo el efecto disparado por un acierto antes de apagarse solo (segundos).")]
    [Min(0.1f)] public float duracionEfecto = 2.5f;

    [Tooltip("Probabilidad (0 a 1) de que un acierto dispare un efecto. 1 = en todos los aciertos.")]
    [Range(0f, 1f)] public float probabilidad = 0.5f;

    private Coroutine rutinaActual;

    private void Awake()
    {
        if (puente == null) puente = GetComponent<CrossPC_OculusBridge>();
    }

    private void OnEnable()
    {
        if (puente != null) puente.PoseAcertada += AlAcertarPose;
    }

    private void OnDisable()
    {
        if (puente != null) puente.PoseAcertada -= AlAcertarPose;
    }

    // El parametro ConfiguracionLuces (del nuevo sistema de luces, ControlLucesEscena) no se
    // usa aqui: el efecto de audio reacciona igual sin importar que configuracion de luces se haya mandado.
    private void AlAcertarPose(ConfiguracionLuces configuracionLuces)
    {
        if (puente == null || Random.value > probabilidad) return;

        // El pipeline cooperativo fuerza el crossfader hacia el canal de referencia del chart
        // (DJPipelineEvaluator.StartPipelineFromCountdown), asi que ese es el unico canal que
        // realmente suena durante la ronda.
        int canal = (DJPipelineEvaluator.Instance != null && DJPipelineEvaluator.Instance.activeChart != null)
            ? DJPipelineEvaluator.Instance.activeChart.referenceChannel
            : 1;

        FXSelector selector = canal == 2 ? puente.fxSelectorCh2 : puente.fxSelectorCh1;
        if (selector == null) return;

        int slot = Random.Range(1, 6); // 1 a 5: Reverb, Delay, Distortion, LowPass, Flanger

        if (rutinaActual != null) StopCoroutine(rutinaActual);
        rutinaActual = StartCoroutine(RutinaEfecto(selector, slot));
    }

    private IEnumerator RutinaEfecto(FXSelector selector, int slot)
    {
        selector.SelectEffect(slot);
        selector.ActivateSelected();

        yield return new WaitForSeconds(duracionEfecto);

        selector.Deactivate();
        rutinaActual = null;
    }
}
