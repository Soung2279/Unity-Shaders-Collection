using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Game.Editor.StageTools
{
    [Serializable]
    internal sealed class StageCaptureSettings
    {
        internal const string SettingsPath = "UserSettings/StageCapture.json";
        public string scanFolder = "Assets/GameAsset/Prefab/Stage";
        public string outputFolder = "";
        public int ratioWidth = 16;
        public int ratioHeight = 9;
        public int outputWidth = 3840;
        public float padding = 0.05f;
        public Color background = new Color(0.12f, 0.15f, 0.18f, 1f);
        public bool transparent;
        public bool manualBackground;
        public bool overwrite;
        public bool sampleAnimations;
        public bool particles;
        public float sampleTime = 1f;
        public int seed = 12345;
        public bool presentation;
        public float lightIntensity = 1f;
        public List<StageCaptureMap> maps = new List<StageCaptureMap>();
        public List<string> additionalPrefabGuids = new List<string>();

        internal float Aspect => (float)Mathf.Max(1, ratioWidth) / Mathf.Max(1, ratioHeight);
        internal int OutputHeight => Mathf.Max(1, Mathf.RoundToInt(outputWidth / Aspect));
        internal string RatioKey
        {
            get
            {
                int a = Mathf.Max(1, ratioWidth), b = Mathf.Max(1, ratioHeight);
                int x = a, y = b;
                while (y != 0) { int remainder = x % y; x = y; y = remainder; }
                return (a / x) + "x" + (b / x);
            }
        }

        internal StageCaptureMap Map(string guid)
        {
            var value = maps.Find(m => m.guid == guid);
            if (value == null) { value = new StageCaptureMap { guid = guid }; maps.Add(value); }
            return value;
        }

        internal static StageCaptureSettings Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                    return JsonUtility.FromJson<StageCaptureSettings>(File.ReadAllText(SettingsPath)) ?? new StageCaptureSettings();
            }
            catch (Exception e) { Debug.LogWarning("[地图截图] 设置读取失败：" + e.Message); }
            return new StageCaptureSettings();
        }

        internal void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
            string temp = SettingsPath + ".tmp";
            try
            {
                File.WriteAllText(temp, JsonUtility.ToJson(this, true));
                if (File.Exists(SettingsPath)) File.Replace(temp, SettingsPath, null);
                else File.Move(temp, SettingsPath);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }

    [Serializable]
    internal sealed class StageCaptureMap
    {
        public string guid;
        public List<StageCaptureFrame> frames = new List<StageCaptureFrame>();
        public List<StageCaptureNode> nodes = new List<StageCaptureNode>();

        internal StageCaptureFrame Frame(string ratio)
        {
            var frame = frames.Find(f => f.ratio == ratio);
            if (frame == null) { frame = new StageCaptureFrame { ratio = ratio }; frames.Add(frame); }
            return frame;
        }
    }

    [Serializable]
    internal sealed class StageCaptureFrame
    {
        public string ratio;
        public bool manual;
        public Vector2 center;
        public float halfHeight = 10f;
    }

    [Serializable]
    internal sealed class StageCaptureNode
    {
        public string path;
        public bool visible = true;
        public bool includeBounds = true;
    }
}
