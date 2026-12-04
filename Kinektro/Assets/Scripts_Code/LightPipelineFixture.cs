using System.Collections;
using UnityEngine;

// Representa una de las ~18 luces "Spot Kinect" de la escena. El LightPipelineController
// le ordena ejecutar el cue correspondiente del LightPipelineChart estatico. Mientras el
// pipeline controla esta luz, se desactiva su reaccion global (FocoKinect) para que no
// compitan por el mismo Light/Transform al mismo tiempo.
[DisallowMultipleComponent]
public sealed class LightPipelineFixture : MonoBehaviour
{
    [Tooltip("Luz controlada por este fixture. Si se deja vacio, se busca en este objeto o en sus hijos.")]
    [SerializeField] private Light foco;

    [Tooltip("Transform que gira para el barrido de la luz. Si se deja vacio, se usa el padre de este objeto.")]
    [SerializeField] private Transform pivote;

    [Tooltip("FocoKinect de esta misma luz, si existe. Se pausa mientras el pipeline la controla.")]
    [SerializeField] private FocoKinect reaccionGlobal;

    private Color colorReposo;
    private float intensidadReposo;
    private Quaternion rotacionReposo;
    private Coroutine coroutineActual;

    private void Awake()
    {
        if (foco == null) foco = GetComponent<Light>();
        if (foco == null) foco = GetComponentInChildren<Light>();
        if (pivote == null) pivote = transform.parent != null ? transform.parent : transform;
        if (reaccionGlobal == null) reaccionGlobal = GetComponent<FocoKinect>();

        if (foco != null)
        {
            colorReposo = foco.color;
            intensidadReposo = foco.intensity;
        }
        rotacionReposo = pivote.localRotation;
    }

    public void AplicarCue(LightCueNode cue)
    {
        if (cue == null || !isActiveAndEnabled) return;
        if (reaccionGlobal != null) reaccionGlobal.ControladoPorPipeline = true;
        if (coroutineActual != null) StopCoroutine(coroutineActual);
        coroutineActual = StartCoroutine(RutinaCue(cue));
    }

    public void LiberarControlPipeline()
    {
        if (coroutineActual != null) StopCoroutine(coroutineActual);
        coroutineActual = null;
        if (reaccionGlobal != null) reaccionGlobal.ControladoPorPipeline = false;
    }

    private IEnumerator RutinaCue(LightCueNode cue)
    {
        switch (cue.accion)
        {
            case LightCueAction.Apagar:
                if (foco != null) foco.intensity = 0f;
                yield break;

            case LightCueAction.Encender:
                if (foco != null)
                {
                    foco.color = cue.color;
                    foco.intensity = cue.intensidad;
                }
                yield break;

            case LightCueAction.Mover:
            {
                Quaternion inicio = pivote.localRotation;
                Quaternion destino = rotacionReposo * Quaternion.AngleAxis(cue.anguloObjetivo, Vector3.right);
                float t = 0f;
                float duracion = Mathf.Max(0.05f, cue.duracion);
                while (t < duracion)
                {
                    t += Time.deltaTime;
                    pivote.localRotation = Quaternion.Slerp(inicio, destino, Mathf.Clamp01(t / duracion));
                    yield return null;
                }
                pivote.localRotation = destino;
                yield break;
            }

            case LightCueAction.Flash:
            default:
            {
                if (foco == null) yield break;
                float t = 0f;
                float duracion = Mathf.Max(0.05f, cue.duracion);
                while (t < duracion)
                {
                    t += Time.deltaTime;
                    float pulso = Mathf.Sin(Mathf.Clamp01(t / duracion) * Mathf.PI);
                    foco.color = Color.Lerp(colorReposo, cue.color, pulso);
                    foco.intensity = intensidadReposo + cue.intensidad * pulso;
                    yield return null;
                }
                foco.color = colorReposo;
                foco.intensity = intensidadReposo;
                yield break;
            }
        }
    }
}
