using System.Runtime.InteropServices;
using FMOD;
using FMODUnity;
using UnityEngine;

public sealed class SonidosPartida : MonoBehaviour
{
    private static SonidosPartida actual;
    private BancoSonidosPartida banco;
    private Sound bateria;
    private Sound falla;
    private Sound finalBueno;
    private Sound finalMalo;
    private Channel canalBateria;
    private Channel canalFalla;
    private Channel canalFinal;

    private static SonidosPartida Obtener()
    {
        if (KinektroSession.Role == KinektroRole.GamePc || KinektroSession.Role == KinektroRole.TutorialPc)
            return null;
        if (actual != null) return actual;

        var banco = Resources.Load<BancoSonidosPartida>("SonidosPartida");
        if (banco == null) return null;
        actual = new GameObject("Sonidos de partida").AddComponent<SonidosPartida>();
        actual.banco = banco;
        return actual;
    }

    internal static void IniciarBateria()
    {
        var reproductor = Obtener();
        if (reproductor == null || reproductor.canalBateria.hasHandle()) return;
        reproductor.canalBateria = Reproducir(ref reproductor.bateria, reproductor.banco.bateria, true, 0.30f);
    }

    internal static void DetenerBateria()
    {
        if (actual != null) Detener(ref actual.canalBateria);
    }

    internal static void ReproducirFalla()
    {
        var reproductor = Obtener();
        if (reproductor == null) return;
        Detener(ref reproductor.canalFalla);
        reproductor.canalFalla = Reproducir(ref reproductor.falla, reproductor.banco.falla, false, 0.65f);
    }

    internal static void ReproducirFinal(bool bueno)
    {
        var reproductor = Obtener();
        if (reproductor == null) return;
        Detener(ref reproductor.canalFinal);
        reproductor.canalFinal = bueno
            ? Reproducir(ref reproductor.finalBueno, reproductor.banco.finalBueno, false, 0.70f)
            : Reproducir(ref reproductor.finalMalo, reproductor.banco.finalMalo, false, 0.70f);
    }

    internal static void DetenerFinal()
    {
        if (actual != null) Detener(ref actual.canalFinal);
    }

    private static Channel Reproducir(ref Sound sonido, byte[] datos, bool loop, float volumen)
    {
        if (datos == null || datos.Length == 0) return default;
        var sistema = RuntimeManager.CoreSystem;
        if (!sonido.hasHandle())
        {
            var datosSonido = new CREATESOUNDEXINFO
            {
                cbsize = Marshal.SizeOf<CREATESOUNDEXINFO>(),
                length = (uint)datos.Length
            };
            MODE modo = MODE.OPENMEMORY | MODE.CREATESAMPLE | MODE._2D | (loop ? MODE.LOOP_NORMAL : MODE.LOOP_OFF);
            RESULT importado = sistema.createSound(datos, modo, ref datosSonido, out sonido);
            if (importado != RESULT.OK)
            {
                UnityEngine.Debug.LogWarning($"[Sonidos de partida] Audio no disponible: {importado}.");
                sonido = default;
                return default;
            }
        }

        if (sistema.playSound(sonido, default, true, out Channel canal) != RESULT.OK) return default;
        canal.setVolume(volumen);
        canal.setPaused(false);
        return canal;
    }

    private static void Detener(ref Channel canal)
    {
        if (canal.hasHandle() && RuntimeManager.IsInitialized) canal.stop();
        canal = default;
    }

    private void OnDestroy()
    {
        if (actual == this) actual = null;
        if (!RuntimeManager.IsInitialized) return;
        Detener(ref canalBateria);
        Detener(ref canalFalla);
        Detener(ref canalFinal);
        if (bateria.hasHandle()) bateria.release();
        if (falla.hasHandle()) falla.release();
        if (finalBueno.hasHandle()) finalBueno.release();
        if (finalMalo.hasHandle()) finalMalo.release();
    }
}
