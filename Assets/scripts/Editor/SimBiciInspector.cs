// ============================================================
// SimBiciInspector.cs
// Editor generico del Inspector (F4 del plan de parametros). Para los
// componentes y assets de SimBici que usan [Advanced], [AutoRef], [ShowIf] o
// [ReadOnly] (common/InspectorAttributes.cs):
//   - arriba, lo que cambia de una instancia a otra;
//   - los campos [ShowIf] solo cuando aplican (p. ej. el modo elegido);
//   - "Avanzado" (plegado, con aviso): calibracion interna del modelo;
//   - "Referencias" (plegado): referencias que el componente busca solo.
// Los demas tipos (incluidos los de otros paquetes) se dibujan con el
// Inspector por defecto de Unity, sin cambios.
// Los editores propios (Experimento, CyclistNetwork, ...) llaman a
// SimBiciInspectorGUI.Draw en vez de DrawDefaultInspector.
// ============================================================

using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine;
using UnityEngine.UIElements;

[CustomEditor(typeof(MonoBehaviour), true, isFallback = true), CanEditMultipleObjects]
public class SimBiciInspector : Editor
{
    public override VisualElement CreateInspectorGUI()
    {
        if (target != null && SimBiciInspectorGUI.Handles(target.GetType())) return null; // IMGUI propio
        var root = new VisualElement();
        InspectorElement.FillDefaultInspector(root, serializedObject, this);
        return root;
    }

    public override void OnInspectorGUI() => SimBiciInspectorGUI.Draw(serializedObject);
}

[CustomEditor(typeof(ScriptableObject), true, isFallback = true), CanEditMultipleObjects]
public class SimBiciAssetInspector : Editor
{
    public override VisualElement CreateInspectorGUI()
    {
        if (target != null && SimBiciInspectorGUI.Handles(target.GetType())) return null;
        var root = new VisualElement();
        InspectorElement.FillDefaultInspector(root, serializedObject, this);
        return root;
    }

    public override void OnInspectorGUI() => SimBiciInspectorGUI.Draw(serializedObject);
}

public static class SimBiciInspectorGUI
{
    const BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
    static readonly Dictionary<Type, bool> handles = new Dictionary<Type, bool>();

    /// <summary>True si el tipo es de SimBici y usa alguno de los atributos del Inspector.</summary>
    public static bool Handles(Type t)
    {
        if (t == null) return false;
        if (handles.TryGetValue(t, out bool h)) return h;
        h = false;
        string asm = t.Assembly.GetName().Name;
        if (asm == "SimBici" || asm == "Assembly-CSharp")
            for (var k = t; k != null && k != typeof(MonoBehaviour) && k != typeof(ScriptableObject); k = k.BaseType)
                foreach (var f in k.GetFields(Flags))
                    if (f.IsDefined(typeof(AdvancedAttribute), false) || f.IsDefined(typeof(AutoRefAttribute), false) ||
                        f.IsDefined(typeof(ShowIfAttribute), false) || f.IsDefined(typeof(ReadOnlyAttribute), false))
                    { h = true; break; }
        if (!h && (asm == "SimBici" || asm == "Assembly-CSharp") && Buttons(t).Count > 0) h = true;
        handles[t] = h;
        return h;
    }

    static FieldInfo Field(Type t, string name)
    {
        for (var k = t; k != null; k = k.BaseType)
        {
            var f = k.GetField(name, Flags);
            if (f != null) return f;
        }
        return null;
    }

    /// <summary>Dibuja el objeto con las secciones Avanzado y Referencias. Con skip, omite esos campos (los dibuja el editor propio).</summary>
    public static void Draw(SerializedObject so, params string[] skip)
    {
        so.UpdateIfRequiredOrScript();
        var type = so.targetObject.GetType();
        var advanced = new List<string>();
        var refs = new List<string>();

        var it = so.GetIterator();
        for (bool enter = true; it.NextVisible(enter); enter = false)
        {
            if (it.propertyPath == "m_Script")
            {
                using (new EditorGUI.DisabledScope(true)) EditorGUILayout.PropertyField(it);
                continue;
            }
            if (Array.IndexOf(skip, it.propertyPath) >= 0) continue;
            var f = Field(type, it.name);
            if (f != null && f.IsDefined(typeof(AutoRefAttribute), false)) { refs.Add(it.propertyPath); continue; }
            if (f != null && f.IsDefined(typeof(AdvancedAttribute), false)) { advanced.Add(it.propertyPath); continue; }
            DrawField(so, type, f, it.Copy());
        }

        DrawButtons(so, type);

        if (advanced.Count > 0 && Foldout(type, "adv", "Avanzado (calibracion del modelo)"))
        {
            EditorGUI.indentLevel++;
            EditorGUILayout.HelpBox("Calibracion interna: cambiar solo con un motivo y anotarlo. " +
                                    "Lo que define la condicion del experimento esta en el menu central (ConfiguracionExperimento).",
                                    MessageType.Info);
            foreach (var p in advanced) DrawField(so, type, Field(type, p), so.FindProperty(p));
            EditorGUI.indentLevel--;
        }
        if (refs.Count > 0 && Foldout(type, "ref", "Referencias (vacias = se buscan solas)"))
        {
            EditorGUI.indentLevel++;
            foreach (var p in refs) DrawField(so, type, Field(type, p), so.FindProperty(p));
            EditorGUI.indentLevel--;
        }
        so.ApplyModifiedProperties();
    }

    static readonly Dictionary<Type, List<MethodInfo>> buttons = new Dictionary<Type, List<MethodInfo>>();

    static List<MethodInfo> Buttons(Type t)
    {
        if (buttons.TryGetValue(t, out var list)) return list;
        list = new List<MethodInfo>();
        for (var k = t; k != null && k != typeof(MonoBehaviour) && k != typeof(ScriptableObject); k = k.BaseType)
            foreach (var m in k.GetMethods(Flags | BindingFlags.Static))
                if (m.GetParameters().Length == 0 && m.IsDefined(typeof(InspectorButtonAttribute), false)) list.Add(m);
        buttons[t] = list;
        return list;
    }

    // Botones de los metodos con [InspectorButton], debajo de los campos visibles
    static void DrawButtons(SerializedObject so, Type type)
    {
        var list = Buttons(type);
        if (list.Count == 0) return;
        EditorGUILayout.Space(2);
        foreach (var m in list)
        {
            var label = m.GetCustomAttribute<InspectorButtonAttribute>().Label;
            if (!GUILayout.Button(label)) continue;
            so.ApplyModifiedProperties();
            foreach (var t in so.targetObjects)
            {
                Undo.RecordObject(t, label);
                m.Invoke(m.IsStatic ? null : t, null);
                EditorUtility.SetDirty(t);
            }
            so.Update();
        }
    }

    static bool Foldout(Type t, string key, string label)
    {
        string k = "SimBiciInspector." + t.FullName + "." + key;
        bool open = SessionState.GetBool(k, false);
        bool now = EditorGUILayout.Foldout(open, label, true, EditorStyles.foldoutHeader);
        if (now != open) SessionState.SetBool(k, now);
        return now;
    }

    static void DrawField(SerializedObject so, Type type, FieldInfo f, SerializedProperty p)
    {
        if (p == null) return;
        if (f != null)
        {
            var cond = f.GetCustomAttribute<ShowIfAttribute>();
            if (cond != null)
            {
                var sib = so.FindProperty(cond.Field);
                if (sib != null ? !Matches(sib, cond.Values) : !MemberIsTrue(so.targetObject, cond.Field)) return;
            }
        }
        bool ro = f != null && f.IsDefined(typeof(ReadOnlyAttribute), false);
        using (new EditorGUI.DisabledScope(ro))
            EditorGUILayout.PropertyField(p, true);
    }

    // Condicion que no es un campo serializado: una propiedad bool del componente
    // (p. ej. un modo que vive en el menu central). Nombre mal escrito = se muestra.
    static bool MemberIsTrue(UnityEngine.Object target, string name)
    {
        const BindingFlags any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        for (var k = target.GetType(); k != null; k = k.BaseType)
        {
            var prop = k.GetProperty(name, any | BindingFlags.DeclaredOnly);
            if (prop != null && prop.PropertyType == typeof(bool))
            {
                try { return (bool)prop.GetValue(target); } catch { return true; }
            }
        }
        return true;
    }

    static bool Matches(SerializedProperty p, object[] values)
    {
        foreach (var v in values)
        {
            switch (p.propertyType)
            {
                case SerializedPropertyType.Boolean:
                    if (v is bool b && p.boolValue == b) return true;
                    break;
                case SerializedPropertyType.Enum:
                    if (v is Enum e)
                    {
                        int idx = p.enumValueIndex;
                        if (idx >= 0 && idx < p.enumNames.Length && p.enumNames[idx] == e.ToString()) return true;
                    }
                    else if (v is int iv && p.intValue == iv) return true;
                    break;
                case SerializedPropertyType.Integer:
                    if (v is int i && p.intValue == i) return true;
                    break;
            }
        }
        return false;
    }
}
