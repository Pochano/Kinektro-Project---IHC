using System;
using System.Globalization;

public enum EfectoPose { None, Reverb, Delay, Distortion, LowPass, Flanger }

internal readonly struct EfectoPorPose
{
    internal EfectoPose Tipo { get; }
    internal int Canal { get; }
    internal int DuracionMs { get; }

    private EfectoPorPose(EfectoPose tipo, int canal, int duracionMs)
    {
        Tipo = tipo;
        Canal = canal;
        DuracionMs = duracionMs;
    }

    internal static EfectoPorPose Leer(string[] partes)
    {
        if ((partes.Length != 7 && partes.Length != 8) || !Enum.TryParse(partes[4], true, out EfectoPose tipo) ||
            tipo < EfectoPose.Reverb || tipo > EfectoPose.Flanger ||
            !string.Equals(partes[4], tipo.ToString(), StringComparison.OrdinalIgnoreCase) ||
            !int.TryParse(partes[5], NumberStyles.None, CultureInfo.InvariantCulture, out int canal) ||
            (canal != 1 && canal != 2) ||
            !int.TryParse(partes[6], NumberStyles.None, CultureInfo.InvariantCulture, out int duracionMs) ||
            duracionMs < 250 || duracionMs > 10000)
            return default;

        return new EfectoPorPose(tipo, canal, duracionMs);
    }
}
