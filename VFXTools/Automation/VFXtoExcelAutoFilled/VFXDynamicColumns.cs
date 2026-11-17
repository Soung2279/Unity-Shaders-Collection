using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;
using UnityEditor;

namespace Game.Editor.VFXTools.Automation.VFXtoExcelAutoFilled
{
    [Serializable]
    internal class VFXExtraField
    {
        public string key;
        public string label;
        public string type;
        public string value;
        public int column;
    }

    internal static class VFXDynamicColumns
    {
        [Serializable] private class Schema { public VFXExtraField[] items; }
        private static readonly HashSet<string> Known = new HashSet<string>
        { "ID", "Name", "Res", "Type", "Range", "Scale", "PosType", "DirType", "SoundID", "IsHit", "IsShock", "ShockLateTime", "remark" };

        public static VFXExtraField[] ReadExtras(string path)
        {
            if (!File.Exists(path)) return new VFXExtraField[0];
            var schema = JsonUtility.FromJson<Schema>(File.ReadAllText(path, System.Text.Encoding.UTF8));
            var fields = new List<VFXExtraField>();
            foreach (var field in schema.items)
                if (!Known.Contains(field.key)) fields.Add(field);
            return fields.ToArray();
        }

        public static VFXExtraField[] Clone(VFXExtraField[] fields)
        {
            if (fields == null) return new VFXExtraField[0];
            var result = new VFXExtraField[fields.Length];
            for (int i = 0; i < fields.Length; i++)
                result[i] = JsonUtility.FromJson<VFXExtraField>(JsonUtility.ToJson(fields[i]));
            return result;
        }

        public static string Json(VFXExtraField[] fields)
        {
            var items = new List<string>();
            if (fields != null) foreach (var field in fields) items.Add(JsonUtility.ToJson(field));
            return "[" + string.Join(",", items) + "]";
        }

        public static VFXExtraField Find(VFXExtraField[] fields, string key)
        {
            if (fields != null) foreach (var field in fields) if (field.key == key) return field;
            return null;
        }

        public static string GetTooltip(VFXExtraField field)
        {
            if (field.key == "IsLimitCount")
                return "开启后，该特效使用对象池时受数量上限控制；关闭则不受此限制。";
            return field.type == "bool" ? field.label + "：开启表示是，关闭表示否。" : field.label;
        }

        public static void DrawFields(VFXExtraField[] fields)
        {
            if (fields == null || fields.Length == 0) return;
            foreach (var field in fields)
            {
                var content = new GUIContent(field.label, GetTooltip(field));
                if (field.type == "bool")
                {
                    EditorGUI.BeginChangeCheck();
                    bool value = EditorGUILayout.Toggle(content, field.value == "1");
                    if (EditorGUI.EndChangeCheck()) field.value = value ? "1" : "0";
                }
                else field.value = EditorGUILayout.TextField(content, field.value ?? "");
            }
        }
    }
}
