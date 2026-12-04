using System;
using System.Globalization;
using UnityEngine;

[Serializable]
public sealed class PasoKinectPipeline
{
    [Tooltip("Nombre de la pose en la biblioteca de Kinect, por ejemplo BrazosArriba.")]
    public string pose;
    [Range(0, 30)] public float esperaAntes;
    [Range(0.25f, 30)] public float ventana = 2f;

    public ConfiguracionLuces luzAlAcertar;
    public EfectoPose efectoAlAcertar;
    [Range(1, 2)] public int canalEfecto = 1;
    [Range(0.25f, 10f)] public float duracionEfecto = 2f;

    internal string CrearMensaje(long partida, int id)
    {
        string luz = luzAlAcertar != null ? luzAlAcertar.clave : "NULL";
        string efecto = efectoAlAcertar == EfectoPose.None ? "NULL" : efectoAlAcertar.ToString();
        return FormattableString.Invariant($"PIPELINE_STEP|{partida}|{id}|{pose}|{Ms(esperaAntes)}|{Ms(ventana)}|{luz}|{efecto}|{canalEfecto}|{Ms(duracionEfecto)}");
    }

    internal static bool CampoValido(string texto) => !string.IsNullOrWhiteSpace(texto) && texto.Length <= 80 &&
        texto.IndexOfAny(new[] { '|', '\r', '\n' }) < 0;

    private static int Ms(float segundos) => Mathf.RoundToInt(segundos * 1000f);
}

// DTO del paso recibido. La clave de luz y los datos FX se devuelven únicamente en un acierto.
internal readonly struct PasoKinectRecibido
{
    internal readonly string Pose;
    internal readonly float Espera;
    internal readonly float Ventana;
    internal readonly string Retorno;

    internal PasoKinectRecibido(string pose, float espera, float ventana, string retorno = null)
    {
        Pose = pose;
        Espera = espera;
        Ventana = ventana;
        Retorno = retorno;
    }

    internal static bool Leer(string[] campos, out PasoKinectRecibido paso)
    {
        paso = default;
        if (campos.Length != 10 || !PasoKinectPipeline.CampoValido(campos[3]) ||
            !int.TryParse(campos[4], NumberStyles.None, CultureInfo.InvariantCulture, out int espera) ||
            !int.TryParse(campos[5], NumberStyles.None, CultureInfo.InvariantCulture, out int ventana) ||
            espera > 30000 || ventana < 250 || ventana > 30000) return false;

        paso = new PasoKinectRecibido(campos[3], espera / 1000f, ventana / 1000f,
            string.Join("|", campos, 7, 3) + "|" + campos[6]);
        return true;
    }
}

[Serializable]
public sealed class CargaViniloPipeline
{
    public VinylMetadata cancion;
    [Tooltip("Cuántos segundos antes de la nota se presenta el disco en Base_3 y se permite colocarlo.")]
    [Min(0)] public float anticipacion = 3f;
    [Tooltip("Segundo de la ronda en que entra la pista en la mezcla.")]
    [Min(0)] public float entradaEnMezcla;
    [Tooltip("Segundo desde el que se reproduce el archivo al llegar a la entrada de la mezcla.")]
    [Min(0)] public float inicioEnCancion;
}
