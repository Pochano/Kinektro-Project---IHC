using UnityEngine;

[RequireComponent(typeof(Animator))]
[DisallowMultipleComponent]
public sealed class BailarinAleatorio : MonoBehaviour
{
    [SerializeField] private PaletaBailarines paleta;

    private static readonly int ColorBase = Shader.PropertyToID("_BaseColor");
    private static readonly int ColorAlternativo = Shader.PropertyToID("_Color");

    private static readonly int[] Estados =
    {
        Animator.StringToHash("Base Layer.TSilly"),
        Animator.StringToHash("Base Layer.BreakDance"),
        Animator.StringToHash("Base Layer.Rumba"),
        Animator.StringToHash("Base Layer.Twerk"),
        Animator.StringToHash("Base Layer.Twist"),
    };

    private const int Capa = 0;
    private const float FinDelBaile = 0.95f;
    private const float DuracionMezcla = 0.12f;

    private Animator animador;
    private int baileActual;
    private int repeticionesConsecutivas;
    private bool esperandoInicio;

    private void Awake()
    {
        animador = GetComponent<Animator>();
        if (paleta == null || !paleta.TryElegirColor(out Color color)) return;

        var propiedades = new MaterialPropertyBlock();
        foreach (var renderer in GetComponentsInChildren<Renderer>(true))
        {
            var materiales = renderer.sharedMaterials;
            for (int i = 0; i < materiales.Length; i++)
            {
                Material material = materiales[i];
                if (material == null) continue;
                int propiedad = material.HasProperty(ColorBase) ? ColorBase : ColorAlternativo;
                if (!material.HasProperty(propiedad)) continue;

                renderer.GetPropertyBlock(propiedades, i);
                propiedades.SetColor(propiedad, color);
                renderer.SetPropertyBlock(propiedades, i);
            }
        }
    }

    private void OnEnable()
    {
        baileActual = Random.Range(0, Estados.Length);
        repeticionesConsecutivas = 1;
        esperandoInicio = true;
        animador.Play(Estados[baileActual], Capa, 0f);
    }

    private void LateUpdate()
    {
        var estado = animador.GetCurrentAnimatorStateInfo(Capa);
        if (animador.IsInTransition(Capa) || estado.fullPathHash != Estados[baileActual])
            return;

        if (estado.normalizedTime < FinDelBaile)
        {
            esperandoInicio = false;
            return;
        }
        if (esperandoInicio) return;

        int siguiente = ElegirSiguiente(baileActual, repeticionesConsecutivas);
        esperandoInicio = true;
        if (siguiente == baileActual)
        {
            repeticionesConsecutivas++;
            animador.Play(Estados[baileActual], Capa, 0f);
            return;
        }

        baileActual = siguiente;
        repeticionesConsecutivas = 1;
        animador.CrossFadeInFixedTime(Estados[baileActual], DuracionMezcla, Capa, 0f);
    }

    private static int ElegirSiguiente(int actual, int consecutivos)
    {
        float probabilidadDeRepetir = consecutivos switch
        {
            1 => 0.30f,
            2 => 0.25f,
            _ => 0.15f,
        };
        if (Random.value < probabilidadDeRepetir) return actual;

        int otro = Random.Range(0, Estados.Length - 1);
        return otro < actual ? otro : otro + 1;
    }
}
