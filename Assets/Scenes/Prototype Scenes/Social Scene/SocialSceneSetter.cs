using UnityEngine;

namespace Core
{
    // ── Social ─────────────────────────────────────────────────────────────

    public class SocialSceneSetter : SceneSetter
    {
        protected override INPUTACTION_MAP InitialActionMap => INPUTACTION_MAP.Social;

        public GameObject inputsHints;

        protected override void OnSceneReady()
        {
            #if UNITY_EDITOR || DEVELOPMENT_BUILD
            Debug.Log($"[SocialSceneSetter] Scene ready — {InitialActionMap} map active.");
            #endif
        }
    }
}