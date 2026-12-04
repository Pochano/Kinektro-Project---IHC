using System.Collections.Generic;
using UnityEngine;

internal sealed class VinilosPipelineOficial
{
    private sealed class Entrada
    {
        internal PipelineNode Nota;
        internal TurntableDeck Plato;
        internal VinylData Disco;
    }

    private readonly ShelfManager biblioteca;
    private readonly DJ_Manager audio;
    private readonly List<Entrada> entradas = new List<Entrada>();
    private readonly CargaViniloPipeline[] pistasSonando = new CargaViniloPipeline[2];
    private PipelineNode reto;
    private VinylData discoDelReto;

    internal VinilosPipelineOficial(ShelfManager biblioteca, DJ_Manager audio)
    {
        this.biblioteca = biblioteca;
        this.audio = audio;
    }

    internal bool HayEntradasPendientes => entradas.Count > 0;

    internal int PosicionPrevistaMs(int canal, float tiempo)
    {
        CargaViniloPipeline pista = pistasSonando[canal - 1];
        return pista == null || tiempo < pista.entradaEnMezcla ? -1 :
            Mathf.RoundToInt((pista.inicioEnCancion + tiempo - pista.entradaEnMezcla) * 1000f);
    }

    internal bool EsperaEntrada(int canal)
    {
        foreach (Entrada entrada in entradas)
            if (entrada.Plato.deckController.channelNumber == canal) return true;
        return false;
    }

    internal void Preparar(List<PipelineNode> notas, float tiempo)
    {
        if (reto != null) return;
        foreach (PipelineNode nota in notas)
        {
            if (nota.isEvaluated || !DJPipelineRules.EsVinilo(nota.targetControl) || tiempo < nota.InicioVentanaOficial)
                continue;

            reto = nota;
            if (tiempo <= nota.targetTime + nota.timeWindow)
                discoDelReto = biblioteca.CrearViniloPipeline(nota.vinilo.cancion, enBase: true);
            return;
        }
    }

    internal PipelineNode Colocar(TurntableDeck plato, VinylData disco, float tiempo)
    {
        if (reto == null || disco != discoDelReto || plato != PlatoDe(reto) || tiempo > reto.targetTime + reto.timeWindow)
            return null;

        PipelineNode nota = reto;
        biblioteca.DesocuparBasePipeline(disco);
        Programar(nota, plato, disco);
        reto = null;
        discoDelReto = null;
        return nota;
    }

    internal void Forzar(PipelineNode nota)
    {
        if (reto == nota)
        {
            biblioteca.RetirarViniloPipeline(discoDelReto);
            discoDelReto = null;
            reto = null;
        }

        var disco = biblioteca.CrearViniloPipeline(nota.vinilo.cancion, enBase: false);
        Programar(nota, PlatoDe(nota), disco);
    }

    private TurntableDeck PlatoDe(PipelineNode nota) => DJPipelineRules.Canal(nota.targetControl) == 1
        ? audio.deckChannel1 : audio.deckChannel2;

    private void Programar(PipelineNode nota, TurntableDeck plato, VinylData disco)
    {
        if (disco == null) return;
        int previa = entradas.FindIndex(entrada => entrada.Plato == plato);
        if (previa >= 0) entradas.RemoveAt(previa);
        biblioteca.RetirarViniloPipeline(plato.currentVinyl);
        plato.AsentarViniloPipeline(disco);
        entradas.Add(new Entrada { Nota = nota, Plato = plato, Disco = disco });
    }

    internal void ActualizarAudio(float tiempo)
    {
        for (int i = 0; i < entradas.Count;)
        {
            Entrada entrada = entradas[i];
            CargaViniloPipeline carga = entrada.Nota.vinilo;
            if (tiempo < carga.entradaEnMezcla)
            {
                i++;
                continue;
            }

            entradas.RemoveAt(i);
            if (entrada.Plato.currentVinyl != entrada.Disco)
            {
                biblioteca.RetirarViniloPipeline(entrada.Disco);
                biblioteca.RetirarViniloPipeline(entrada.Plato.currentVinyl);
                entrada.Disco = biblioteca.CrearViniloPipeline(carga.cancion, enBase: false);
                if (entrada.Disco == null) continue;
                entrada.Plato.AsentarViniloPipeline(entrada.Disco);
            }

            int canal = entrada.Plato.deckController.channelNumber;
            audio.ReproducirViniloPipeline(canal, entrada.Disco.trackID - 1, carga.cancion.fmodAudioEvent,
                carga.inicioEnCancion, tiempo - carga.entradaEnMezcla);
            pistasSonando[canal - 1] = carga;
        }
    }

    internal void Cancelar()
    {
        biblioteca.RetirarViniloPipeline(discoDelReto);
        discoDelReto = null;
        reto = null;
        entradas.Clear();
        System.Array.Clear(pistasSonando, 0, pistasSonando.Length);
    }
}
