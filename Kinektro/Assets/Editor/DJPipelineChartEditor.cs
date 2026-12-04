using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(DJPipelineChart))]
public sealed class DJPipelineChartEditor : Editor
{
    public override void OnInspectorGUI()
    {
        var chart = (DJPipelineChart)target;
        if (!chart.pipelineOficial)
        {
            DrawDefaultInspector();
            return;
        }

        serializedObject.Update();
        EditorGUILayout.PropertyField(serializedObject.FindProperty("trackName"), new GUIContent("Nombre de la ronda"));
        EditorGUILayout.PropertyField(serializedObject.FindProperty("roundEndTime"),
            new GUIContent("Final de ronda (s)", "Cero termina al resolver las notas y las entradas de vinilo."));
        EditorGUILayout.HelpBox("Primero añade LoadVinyl Ch1 o Ch2 y elige el disco. Las notas se ordenan por tiempo. " +
            "Los pasos Kinect se ejecutan en el orden de la lista y la espera se mide desde la pose anterior.", MessageType.Info);
        EditorGUILayout.PropertyField(serializedObject.FindProperty("nodes"), new GUIContent("Notas del DJ"), true);
        serializedObject.ApplyModifiedProperties();

        string error = chart.ValidarOficial();
        if (error != null) EditorGUILayout.HelpBox(error, MessageType.Warning);
    }
}

[CustomPropertyDrawer(typeof(PipelineNode))]
public sealed class NotaPipelineDrawer : PropertyDrawer
{
    private static IEnumerable<(string Nombre, string Titulo)> Campos(SerializedProperty nota)
    {
        var control = (DJControlTarget)nota.FindPropertyRelative("targetControl").intValue;
        bool oficial = nota.serializedObject.FindProperty("pipelineOficial")?.boolValue == true;
        bool vinilo = control == DJControlTarget.LoadVinyl_Ch1 || control == DJControlTarget.LoadVinyl_Ch2;
        yield return ("targetControl", "Control del DJ");
        yield return ("targetTime", "Tiempo objetivo (s)");
        yield return ("timeWindow", oficial ? "Tolerancia después (s)" : "Ventana (s)");
        if (oficial && !vinilo) yield return ("toleranciaAntes", "Tolerancia antes (s)");
        if (!oficial || !DJPipelineRules.IsDiscrete(control))
        {
            yield return ("targetLevel", "Nivel objetivo");
            yield return ("levelTolerance", "Tolerancia de nivel");
        }
        if (!oficial || control == DJControlTarget.LoopToggle_Ch1 || control == DJControlTarget.LoopToggle_Ch2)
            yield return ("loopStep", "Fase de Loop");
        if (!oficial) yield return ("configuracionLuces", "Configuración de luces");
        if (oficial && vinilo) yield return ("vinilo", "Carga del vinilo");
        if (oficial) yield return ("pasosKinect", "Pasos de Kinect y retornos");
    }

    public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
    {
        float height = EditorGUIUtility.singleLineHeight;
        if (property.isExpanded)
            foreach (var campo in Campos(property))
                height += EditorGUIUtility.standardVerticalSpacing +
                    EditorGUI.GetPropertyHeight(property.FindPropertyRelative(campo.Nombre), true);
        return height;
    }

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        EditorGUI.BeginProperty(position, label, property);
        var control = (DJControlTarget)property.FindPropertyRelative("targetControl").intValue;
        float tiempo = property.FindPropertyRelative("targetTime").floatValue;
        var encabezado = new GUIContent($"{label.text} · {tiempo:0.##} s · {control}");
        position.height = EditorGUIUtility.singleLineHeight;
        property.isExpanded = EditorGUI.Foldout(position, property.isExpanded, encabezado, toggleOnLabelClick: true);
        if (property.isExpanded)
        {
            using (new EditorGUI.IndentLevelScope())
            {
                foreach (var campo in Campos(property))
                {
                    position.y += position.height + EditorGUIUtility.standardVerticalSpacing;
                    var dato = property.FindPropertyRelative(campo.Nombre);
                    position.height = EditorGUI.GetPropertyHeight(dato, true);
                    EditorGUI.PropertyField(position, dato, new GUIContent(campo.Titulo, dato.tooltip), true);
                }
            }
        }
        EditorGUI.EndProperty();
    }
}
