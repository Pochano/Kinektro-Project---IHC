using System.IO;
using System.Linq;
using UnityEditor.AssetImporters;
using UnityEngine;

[ScriptedImporter(1, "sonidospartida")]
internal sealed class SonidosPartidaImporter : ScriptedImporter
{
    public override void OnImportAsset(AssetImportContext ctx)
    {
        string[] rutas = File.ReadAllLines(ctx.assetPath).Where(ruta => !string.IsNullOrWhiteSpace(ruta)).ToArray();
        if (rutas.Length != 4)
        {
            ctx.LogImportError("Se necesitan cuatro rutas de audio: Bateria, Falla, Final_Bueno y Final_Malo.");
            return;
        }

        foreach (string ruta in rutas) ctx.DependsOnSourceAsset(ruta);
        foreach (string ruta in rutas)
        {
            if (File.Exists(ruta)) continue;
            ctx.LogImportError($"No se encontró el sonido {ruta}.");
            return;
        }

        var banco = ScriptableObject.CreateInstance<BancoSonidosPartida>();
        banco.bateria = File.ReadAllBytes(rutas[0]);
        banco.falla = File.ReadAllBytes(rutas[1]);
        banco.finalBueno = File.ReadAllBytes(rutas[2]);
        banco.finalMalo = File.ReadAllBytes(rutas[3]);
        ctx.AddObjectToAsset("banco", banco);
        ctx.SetMainObject(banco);
    }
}
