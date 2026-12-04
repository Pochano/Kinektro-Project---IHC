using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(Light))]
public sealed class FocoKinect : MonoBehaviour
{
    [SerializeField] private CrossPC_OculusBridge puente;

    [Header("Barrido local de la cabeza")]
    [SerializeField] private float anguloMinimo;
    [SerializeField] private float anguloMaximo = 45f;
    [SerializeField] private float anguloReposo;

    [Header("Respuesta al acierto")]
    [SerializeField] private Color colorAcierto = new Color32(117, 204, 212, 255);
    [SerializeField, Min(0.05f)] private float duracion = 0.7f;
    [SerializeField, Min(0f)] private float intensidadExtra = 0.55f;

    private Transform cabeza;
    private Light foco;
    private Quaternion orientacionSinGiro;
    private Color colorReposo;
    private float intensidadReposo;
    private float anguloActual;
    private float anguloInicio;
    private float anguloDestino;
    private float instanteAcierto;
    private bool haciaMaximo;
    private bool reaccionActiva;

    // Mientras un LightPipelineController controla esta luz (via LightPipelineFixture),
    // esta reaccion global por cada acierto se desactiva para no competir por el mismo Light/Transform.
    public bool ControladoPorPipeline { get; set; }

    private void Awake()
    {
        foco = GetComponent<Light>();
        cabeza = transform.parent;
        if (cabeza != null) orientacionSinGiro = SinGiroEnX(cabeza.localRotation);
        colorReposo = foco.color;
        intensidadReposo = foco.intensity;
    }

    private void OnEnable()
    {
        if (puente != null) puente.PoseAcertada += Reaccionar;
        haciaMaximo = Mathf.Abs(anguloMaximo - anguloReposo) >= Mathf.Abs(anguloMinimo - anguloReposo);
        Restablecer();
    }

    private void OnDisable()
    {
        if (puente != null) puente.PoseAcertada -= Reaccionar;
        Restablecer();
    }

    [ContextMenu("Probar acierto de Kinect")]
    private void Reaccionar()
    {
        if (!Application.isPlaying || !isActiveAndEnabled || ControladoPorPipeline) return;

        anguloInicio = anguloActual;
        anguloDestino = haciaMaximo ? anguloMaximo : anguloMinimo;
        if (Mathf.Approximately(anguloDestino, anguloReposo))
            anguloDestino = haciaMaximo ? anguloMinimo : anguloMaximo;
        haciaMaximo = !haciaMaximo;
        instanteAcierto = Time.time;
        reaccionActiva = true;
    }

    private void Update()
    {
        if (!reaccionActiva) return;

        float progreso = (Time.time - instanteAcierto) / Mathf.Max(0.05f, duracion);
        if (progreso >= 1f)
        {
            Restablecer();
            return;
        }

        anguloActual = progreso < 0.5f
            ? Mathf.SmoothStep(anguloInicio, anguloDestino, progreso * 2f)
            : Mathf.SmoothStep(anguloDestino, anguloReposo, progreso * 2f - 1f);
        if (cabeza != null)
            cabeza.localRotation = orientacionSinGiro * Quaternion.AngleAxis(anguloActual, Vector3.right);

        float pulso = Mathf.Sin(progreso * Mathf.PI);
        foco.color = Color.Lerp(colorReposo, colorAcierto, pulso);
        foco.intensity = intensidadReposo + intensidadExtra * pulso;
    }

    private void Restablecer()
    {
        reaccionActiva = false;
        anguloActual = anguloReposo;
        if (cabeza != null)
            cabeza.localRotation = orientacionSinGiro * Quaternion.AngleAxis(anguloReposo, Vector3.right);
        foco.color = colorReposo;
        foco.intensity = intensidadReposo;
    }

    private static Quaternion SinGiroEnX(Quaternion rotacion)
    {
        float giro = 2f * Mathf.Atan2(rotacion.x, rotacion.w) * Mathf.Rad2Deg;
        return rotacion * Quaternion.AngleAxis(-giro, Vector3.right);
    }
}
