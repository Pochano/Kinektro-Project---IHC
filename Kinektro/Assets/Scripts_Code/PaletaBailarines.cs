using UnityEngine;

[CreateAssetMenu(menuName = "Kinektro/Paleta de bailarines")]
public sealed class PaletaBailarines : ScriptableObject
{
    [SerializeField] private Color[] colores =
    {
        new Color32(117, 204, 212, 255),
        new Color32(234, 169, 191, 255),
        new Color32(168, 205, 165, 255),
        new Color32(228, 143, 144, 255),
        new Color32(158, 185, 226, 255),
        new Color32(237, 220, 156, 255),
        new Color32(239, 180, 135, 255),
    };

    internal bool TryElegirColor(out Color color)
    {
        if (colores == null || colores.Length == 0)
        {
            color = default;
            return false;
        }

        color = colores[Random.Range(0, colores.Length)];
        return true;
    }
}
