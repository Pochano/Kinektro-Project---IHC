using UnityEngine;
using UnityEngine.Rendering;

[DisallowMultipleComponent]
[RequireComponent(typeof(Light))]
public sealed class FocoKinect : MonoBehaviour
{
    [Header("Desplazamientos desde la posición de reposo")]
    [SerializeField] private Vector2 inclinacion;
    [SerializeField] private Vector2 barridoLateral;
    [SerializeField, Min(0.1f)] private float longitudHaz = 5f;

    private static readonly int ColorHaz = Shader.PropertyToID("_BeamColor");

    private Transform cabeza;
    private Quaternion reposo;
    private Vector3 verticalLocal;
    private Light foco;
    private float intensidadReposo;
    private bool encendidoReposo;
    private Color colorReposo;
    private Transform haz;
    private MeshRenderer renderHaz;
    private MaterialPropertyBlock propiedades;
    private Vector2 giro;
    private Vector2 giroInicio;
    private Color colorInicio;
    private float brilloActual = 1f;
    private float brilloInicio = 1f;

    internal void Preparar(Transform escenario, Mesh malla, Material material)
    {
        foco = GetComponent<Light>();
        cabeza = transform.parent;
        reposo = cabeza.localRotation;
        verticalLocal = cabeza.parent.InverseTransformDirection(escenario != null ? escenario.up : Vector3.up);
        intensidadReposo = foco.intensity;
        encendidoReposo = foco.enabled;
        colorReposo = foco.color;

        var objetoHaz = new GameObject("Haz");
        objetoHaz.layer = gameObject.layer;
        haz = objetoHaz.transform;
        haz.SetParent(transform, false);
        objetoHaz.AddComponent<MeshFilter>().sharedMesh = malla;
        renderHaz = objetoHaz.AddComponent<MeshRenderer>();
        renderHaz.sharedMaterial = material;
        renderHaz.shadowCastingMode = ShadowCastingMode.Off;
        renderHaz.receiveShadows = false;
        renderHaz.lightProbeUsage = LightProbeUsage.Off;
        propiedades = new MaterialPropertyBlock();
    }

    internal void IniciarCambio()
    {
        giroInicio = giro;
        colorInicio = foco.color;
        brilloInicio = brilloActual;
    }

    internal void Aplicar(float recorridoX, float recorridoLateral, Color color, float brillo,
        float transicion, float pesoMovimiento)
    {
        var objetivo = new Vector2(
            recorridoX < 0f ? 0f : Mathf.Lerp(inclinacion.x, inclinacion.y, recorridoX),
            recorridoLateral < 0f ? 0f : Mathf.Lerp(barridoLateral.x, barridoLateral.y, recorridoLateral));
        giro = Vector2.Lerp(giroInicio, objetivo * pesoMovimiento, transicion);
        cabeza.localRotation = Quaternion.AngleAxis(giro.y, verticalLocal) * reposo *
            Quaternion.AngleAxis(giro.x, Vector3.right);
        foco.color = Color.Lerp(colorInicio, color, transicion);
        brilloActual = Mathf.Lerp(brilloInicio, brillo, transicion);
    }

    internal void Refrescar(float opacidad)
    {
        float brillo = Mathf.Max(0f, brilloActual);
        foco.enabled = encendidoReposo && brillo > 0.001f;
        foco.intensity = intensidadReposo * brillo;
        renderHaz.enabled = foco.enabled && opacidad > 0f;
        if (!renderHaz.enabled) return;

        float longitud = Mathf.Min(longitudHaz, foco.range);
        float radio = Mathf.Tan(foco.spotAngle * 0.5f * Mathf.Deg2Rad) * longitud;
        Vector3 escala = transform.lossyScale;
        haz.localScale = new Vector3(radio / Mathf.Max(0.0001f, Mathf.Abs(escala.x)),
            radio / Mathf.Max(0.0001f, Mathf.Abs(escala.y)), longitud / Mathf.Max(0.0001f, Mathf.Abs(escala.z)));
        Color tinte = foco.color;
        tinte.a = Mathf.Clamp01(opacidad * brillo);
        propiedades.SetColor(ColorHaz, tinte);
        renderHaz.SetPropertyBlock(propiedades);
    }

    internal void Restaurar()
    {
        if (foco == null) return;
        cabeza.localRotation = reposo;
        foco.color = colorReposo;
        foco.intensity = intensidadReposo;
        foco.enabled = encendidoReposo;
        giro = Vector2.zero;
        brilloActual = 1f;
        renderHaz.enabled = false;
    }
}
