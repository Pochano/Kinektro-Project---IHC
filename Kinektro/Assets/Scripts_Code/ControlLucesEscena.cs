using System;
using UnityEngine;
using UnityEngine.Rendering;

[DisallowMultipleComponent]
public sealed class ControlLucesEscena : MonoBehaviour
{
    [Header("Escena")]
    [SerializeField] private CrossPC_OculusBridge puente;
    [SerializeField] private FuserBeatbarUI relojFmod;
    [SerializeField] private Transform escenario;
    [SerializeField] private Material materialHaz;
    [SerializeField, Range(0f, 0.5f)] private float opacidadHaz = 0.12f;
    [SerializeField, Min(1f)] private float bpmSinMusica = 124f;
    [SerializeField, Min(0.05f)] private float transicionEnTiempos = 0.5f;

    [Header("Focos en el orden del set")]
    [SerializeField] private FocoKinect[] techo;
    [SerializeField] private FocoKinect[] suelo;
    [SerializeField] private FocoKinect[] palcos;

    [Header("Configuraciones")]
    [SerializeField] private ConfiguracionLuces[] configuraciones;
    [SerializeField] private ConfiguracionLuces configuracionDePrueba;
    [Tooltip("Blanca, azul, verde, amarillo, rojo, morada, rosada y celeste.")]
    [SerializeField] private Color[] paleta =
    {
        new Color32(255, 248, 240, 255), new Color32(52, 118, 255, 255),
        new Color32(101, 242, 119, 255), new Color32(255, 217, 76, 255),
        new Color32(255, 72, 68, 255), new Color32(157, 92, 255, 255),
        new Color32(255, 100, 176, 255), new Color32(68, 216, 255, 255)
    };

    private sealed class EstadoSet
    {
        public ConfiguracionLuces configuracion;
        public double inicio;
        public Color colorSorteado;
    }

    private readonly EstadoSet[] activos = { new EstadoSet(), new EstadoSet(), new EstadoSet() };
    private FocoKinect[][] focosPorSet;
    private double tiempoMusical;
    private int turnoAutomatico;
    private Mesh mallaHaz;

    private void Awake()
    {
        focosPorSet = new[] { techo, suelo, palcos };
        mallaHaz = CrearMallaHaz();
        foreach (FocoKinect[] focos in focosPorSet)
            foreach (FocoKinect foco in focos)
                if (foco != null) foco.Preparar(escenario, mallaHaz, materialHaz);
    }

    private void OnEnable()
    {
        if (puente == null) return;
        puente.PoseAcertada += AlAcertarPose;
        puente.LuzOficialAcertada += ActivarConfiguracion;
    }

    private void OnDisable()
    {
        if (puente != null)
        {
            puente.PoseAcertada -= AlAcertarPose;
            puente.LuzOficialAcertada -= ActivarConfiguracion;
        }
        foreach (EstadoSet set in activos) set.configuracion = null;
        if (focosPorSet == null) return;
        foreach (FocoKinect[] focos in focosPorSet)
            foreach (FocoKinect foco in focos)
                if (foco != null) foco.Restaurar();
    }

    private void OnDestroy()
    {
        if (mallaHaz != null) Destroy(mallaHaz);
    }

    private void AlAcertarPose(ConfiguracionLuces configuracion)
    {
        if (configuracion != null)
        {
            ActivarConfiguracion(configuracion);
            return;
        }

        if (configuraciones.Length == 0) return;
        ActivarConfiguracion(configuraciones[turnoAutomatico]);
        turnoAutomatico = (turnoAutomatico + 1) % configuraciones.Length;
    }

    // Mismo identificador que aparece en el asset, por ejemplo "luces_1".
    public void Activar(string clave)
    {
        foreach (ConfiguracionLuces configuracion in configuraciones)
        {
            if (configuracion == null || !string.Equals(configuracion.clave, clave, StringComparison.OrdinalIgnoreCase))
                continue;
            ActivarConfiguracion(configuracion);
            return;
        }
    }

    [ContextMenu("Probar configuración de luces")]
    private void ProbarConfiguracion()
    {
        ActivarConfiguracion(configuracionDePrueba);
    }

    private void ActivarConfiguracion(ConfiguracionLuces configuracion)
    {
        if (!Application.isPlaying || !isActiveAndEnabled || configuracion == null) return;
        int indiceSet = (int)configuracion.set;
        EstadoSet estado = activos[indiceSet];
        estado.configuracion = configuracion;
        estado.inicio = tiempoMusical;
        estado.colorSorteado = paleta.Length == 0 ? Color.white : paleta[UnityEngine.Random.Range(0, paleta.Length)];

        foreach (FocoKinect foco in focosPorSet[indiceSet])
            if (foco != null) foco.IniciarCambio();
    }

    private void LateUpdate()
    {
        // Integrar el BPM conserva la fase cuando Cue o Loop saltan la posición de FMOD.
        float bpm = relojFmod != null && relojFmod.isPlaying && relojFmod.currentTimelineBar > 0
            ? relojFmod.currentBPM : bpmSinMusica;
        tiempoMusical += Time.unscaledDeltaTime * (Mathf.Max(1f, bpm) / 60d);

        for (int indiceSet = 0; indiceSet < activos.Length; indiceSet++)
        {
            EstadoSet estado = activos[indiceSet];
            FocoKinect[] focos = focosPorSet[indiceSet];
            if (estado.configuracion != null) ActualizarSet(estado, focos);
            foreach (FocoKinect foco in focos)
                if (foco != null) foco.Refrescar(opacidadHaz);
        }
    }

    private void ActualizarSet(EstadoSet estado, FocoKinect[] focos)
    {
        float tiempo = (float)(tiempoMusical - estado.inicio);
        float duracionTransicion = Mathf.Max(0.05f, transicionEnTiempos);
        float transicion = Mathf.SmoothStep(0f, 1f, tiempo / duracionTransicion);
        foreach (ConfiguracionLuces.Pista pista in estado.configuracion.pistas)
        {
            float tiempoPista = Mathf.Max(0f, tiempo - pista.retraso);
            float recorrido = CalcularRecorrido(pista, tiempoPista);
            float lateral = pista.movimiento == ConfiguracionLuces.Movimiento.Inclinacion ? -1f : recorrido;
            float peso = pista.retraso <= 0f ? 1f : Mathf.SmoothStep(0f, 1f, tiempoPista / duracionTransicion);
            if (pista.movimiento == ConfiguracionLuces.Movimiento.Cierre)
            {
                peso *= recorrido;
                recorrido = lateral = 0f;
            }
            Color color = CalcularColor(pista, tiempoPista, estado.colorSorteado);
            float brillo = tiempo >= pista.retraso ? CalcularBrillo(pista, tiempoPista) : 1f;

            foreach (int numero in pista.focos)
            {
                if (numero < 1 || numero > focos.Length || focos[numero - 1] == null) continue;
                focos[numero - 1].Aplicar(recorrido, lateral, color, brillo, transicion, peso);
            }
        }
    }

    private Color CalcularColor(ConfiguracionLuces.Pista pista, float tiempoPista, Color colorSorteado)
    {
        if (pista.colores == null || pista.colores.Length == 0) return Color.white;
        int paso = Mathf.FloorToInt(tiempoPista / Mathf.Max(0.25f, pista.tiemposPorColor)) % pista.colores.Length;
        if (pista.duracionesDeColor?.Length == pista.colores.Length)
        {
            float duracionCiclo = 0f;
            foreach (float duracion in pista.duracionesDeColor) duracionCiclo += Mathf.Max(0.25f, duracion);
            float tiempoRestante = Mathf.Repeat(tiempoPista, duracionCiclo);
            for (paso = 0; paso < pista.colores.Length - 1; paso++)
            {
                tiempoRestante -= Mathf.Max(0.25f, pista.duracionesDeColor[paso]);
                if (tiempoRestante < 0f) break;
            }
        }
        int color = (int)pista.colores[paso];
        return color < paleta.Length && color != (int)ColorEscena.Sorteado ? paleta[color] : colorSorteado;
    }

    private static float CalcularRecorrido(ConfiguracionLuces.Pista pista, float tiempoPista)
    {
        if (pista.movimiento == ConfiguracionLuces.Movimiento.Fijo) return -1f;

        float fase = Mathf.Repeat(tiempoPista / Mathf.Max(0.25f, pista.cicloMovimiento), 1f);
        float recorrido = Mathf.SmoothStep(0f, 1f, Mathf.PingPong(fase * 2f, 1f));
        if (pista.movimiento == ConfiguracionLuces.Movimiento.Cierre)
        {
            // Tres tiempos de ida, tres de regreso y dos en reposo.
            if (fase >= 0.75f) return 0f;
            recorrido = Mathf.SmoothStep(0f, 1f, Mathf.PingPong(fase / 0.375f, 1f));
        }
        else if (pista.movimiento == ConfiguracionLuces.Movimiento.SostenerYPlegar)
        {
            // Abre durante dos tiempos, sostiene dos y regresa en cuatro.
            recorrido = Mathf.SmoothStep(0f, 1f, Mathf.Min(fase * 4f, (1f - fase) * 2f));
        }
        return pista.recorridoInverso ? 1f - recorrido : recorrido;
    }

    private static float CalcularBrillo(ConfiguracionLuces.Pista pista, float tiempoPista)
    {
        if (pista.pulso == ConfiguracionLuces.Pulso.Continuo || tiempoPista < pista.desfasePulso) return 1f;

        float fase = Mathf.Repeat(tiempoPista - pista.desfasePulso, Mathf.Max(0.25f, pista.intervaloPulso));
        if (fase >= pista.duracionPulso) return 1f;
        if (pista.pulso == ConfiguracionLuces.Pulso.Titileo) return 0f;
        return 1f + 0.2f * Mathf.Sin(fase / pista.duracionPulso * Mathf.PI);
    }

    private static Mesh CrearMallaHaz()
    {
        const int lados = 20;
        var vertices = new Vector3[lados * 2];
        var normales = new Vector3[vertices.Length];
        var indices = new int[lados * 6];
        for (int lado = 0; lado < lados; lado++)
        {
            float angulo = lado * 2f * Mathf.PI / lados;
            var borde = new Vector3(Mathf.Cos(angulo), Mathf.Sin(angulo), 0f);
            int baseLado = lado * 2;
            int siguiente = (baseLado + 2) % vertices.Length;
            vertices[baseLado] = borde * 0.015f;
            vertices[baseLado + 1] = borde + Vector3.forward;
            normales[baseLado] = normales[baseLado + 1] = (borde - Vector3.forward).normalized;
            int inicio = lado * 6;
            indices[inicio] = baseLado;
            indices[inicio + 1] = siguiente;
            indices[inicio + 2] = baseLado + 1;
            indices[inicio + 3] = siguiente;
            indices[inicio + 4] = siguiente + 1;
            indices[inicio + 5] = baseLado + 1;
        }

        var malla = new Mesh { name = "Haz de foco", vertices = vertices, normals = normales, triangles = indices };
        malla.RecalculateBounds();
        malla.UploadMeshData(true);
        return malla;
    }
}
