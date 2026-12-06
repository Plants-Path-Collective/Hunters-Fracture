using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Core.TutorialSystem
{
    /// <summary>Serialized tutorial progress.</summary>
    [Serializable]
    public class TutorialSaveData
    {
        public int version = 1;
        public List<string> seenTips = new();
    }

    /// <summary>Storage abstraction so the format can change without touching the manager.</summary>
    public interface ITutorialSaveBackend
    {
        /// <summary>Loads saved progress, or empty data when nothing usable exists.</summary>
        TutorialSaveData Load();

        /// <summary>Persists the given progress.</summary>
        void Save(TutorialSaveData data);
    }

    /// <summary>
    /// Stores progress as <c>tutorials.json</c> in <see cref="Application.persistentDataPath"/>.
    /// Writes to a temp file first, and keeps a <c>.corrupt</c> copy if an existing file cannot be read.
    /// </summary>
    public class JsonTutorialSaveBackend : ITutorialSaveBackend
    {
        private const string FileName = "tutorials.json";

        private static string FilePath => Path.Combine(Application.persistentDataPath, FileName);

        public TutorialSaveData Load()
        {
            string path = FilePath;
            if (!File.Exists(path)) return new TutorialSaveData();

            try
            {
                var data = JsonUtility.FromJson<TutorialSaveData>(File.ReadAllText(path));
                if (data == null) throw new InvalidDataException("Tutorial save is empty.");

                data.seenTips ??= new List<string>();
                return data;
            }
            catch (Exception e)
            {
                Debug.LogError($"[TutorialSave] Could not read '{path}': {e.Message}");
                try { File.Copy(path, path + ".corrupt", true); }
                catch (Exception copyError) { Debug.LogWarning($"[TutorialSave] Could not keep a .corrupt copy: {copyError.Message}"); }
                return new TutorialSaveData();
            }
        }

        public void Save(TutorialSaveData data)
        {
            string path = FilePath;
            string temp = path + ".tmp";

            try
            {
                File.WriteAllText(temp, JsonUtility.ToJson(data, true));

                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            catch (Exception e)
            {
                Debug.LogError($"[TutorialSave] Could not write '{path}': {e.Message}");
            }
        }
    }
}