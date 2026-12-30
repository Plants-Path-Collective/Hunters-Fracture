using System;
using System.Collections.Generic;
using UnityEngine;

namespace World
{
    /// <summary>
    /// Remembers which NPCs the player has met (talked to or opened the shop of). Permanent, like the
    /// NPC conversation index, so it survives runs. Used by the map to decide which waypoints to show.
    /// </summary>
    public static class NpcMeetTracker
    {
        private const string SaveKey = "NPC_Met";

        private static HashSet<int> met;

        /// <summary>Raised the first time an NPC is met.</summary>
        public static event Action<int> OnMet;

        public static bool HasMet(int npcID)
        {
            Load();
            return met.Contains(npcID);
        }

        public static void MarkMet(int npcID)
        {
            Load();
            if (!met.Add(npcID)) return;

            Save();
            OnMet?.Invoke(npcID);
        }

        /// <summary>Forgets one NPC. Debug or "new game" tools.</summary>
        public static void Forget(int npcID)
        {
            Load();
            if (met.Remove(npcID)) Save();
        }

        public static void ForgetAll()
        {
            met = new HashSet<int>();
            Save();
        }

        private static void Load()
        {
            if (met != null) return;

            met = new HashSet<int>();
            foreach (string part in PlayerPrefs.GetString(SaveKey, "").Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (int.TryParse(part, out int id)) met.Add(id);
        }

        private static void Save()
        {
            PlayerPrefs.SetString(SaveKey, string.Join(",", met));
            PlayerPrefs.Save();
        }

        // Clears the cache and the handlers when Domain Reload is disabled in the editor.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            met = null;
            OnMet = null;
        }
    }
}