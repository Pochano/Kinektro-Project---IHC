using System;
using UnityEngine;

public enum SetLuces { Techo, Suelo, Palcos }
public enum ColorEscena { Blanca, Azul, Verde, Amarillo, Rojo, Morada, Rosada, Celeste, Sorteado }

[CreateAssetMenu(fileName = "Configuracion de luces", menuName = "Kinektro/Configuración de luces")]
public sealed class ConfiguracionLuces : ScriptableObject
{
    public enum Movimiento { Fijo, Inclinacion, Barrido, Cierre, SostenerYPlegar }
    public enum Pulso { Continuo, Brillo, Titileo }

    [Serializable]
    public sealed class Pista
    {
        public string grupo;
        [Tooltip("Posiciones de los focos en la lista del set, comenzando en 1.")]
        public int[] focos;
        public Movimiento movimiento;
        [Min(0.25f)] public float cicloMovimiento = 4f;
        [Min(0f)] public float retraso;
        public bool recorridoInverso;
        public ColorEscena[] colores = { ColorEscena.Blanca };
        [Min(0.25f)] public float tiemposPorColor = 1f;
        [Tooltip("Opcional. Una duración en tiempos por color, en el mismo orden.")]
        public float[] duracionesDeColor;
        public Pulso pulso;
        [Min(0.25f)] public float intervaloPulso = 4f;
        [Min(0f)] public float desfasePulso;
        [Range(0.04f, 0.5f)] public float duracionPulso = 0.15f;
    }

    public string clave;
    public SetLuces set;
    public Pista[] pistas;
}
