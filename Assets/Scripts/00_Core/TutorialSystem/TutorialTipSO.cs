using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Localization;

namespace Core.TutorialSystem
{
    /// <summary>
    /// Definition of a single tutorial tip. Immutable asset: seen state lives in <see cref="TutorialManager"/>.
    /// </summary>
    [CreateAssetMenu(fileName = "Tip_", menuName = "Tutorial/Tip")]
    public class TutorialTipSO : ScriptableObject
    {
        [Header("Identity")]
        [Tooltip("Stable ID used in the save file. Defaults to the asset name when empty. Do not change it after release.")]
        public string tipID;

        [Tooltip("Group used by the Beeper wiki tab.")]
        public TIP_CATEGORY category;

        [Header("Content")]
        [Tooltip("Localized tip text. Smart Strings are allowed.")]
        public LocalizedString text;

        [Tooltip("Optional icon shown next to the text.")]
        public Sprite icon;

        [Header("Presentation")]
        [Tooltip("Seconds the bubble stays fully visible (unscaled time).")]
        [Min(0.5f)] public float duration = 5f;

        [Tooltip("Higher values are shown first when several tips are waiting.")]
        public int priority;

        [Tooltip("Scenes where this tip may be shown. A tip requested outside them is dropped and re-armed.")]
        public TIP_CONTEXT contexts = TIP_CONTEXT.Social | TIP_CONTEXT.Dungeon | TIP_CONTEXT.Combat;

        [Header("Trigger")]
        [Tooltip("When the tip is requested. Leave empty for tips only requested from code via TutorialManager.Request.")]
        public TutorialTriggerSO trigger;

        [Header("Chaining and gating")]
        [Tooltip("Tips that must be done before this one is armed. 'Done' means seen, or not due again this run when repeating is enabled.")]
        public List<TutorialTipSO> prerequisites = new();

        [Tooltip("Block reasons this tip may show through, e.g. \"dialogue\" for a tip that explains the dialogue UI.")]
        public List<string> allowedBlockReasons = new();

        private void OnValidate()
        {
            if (string.IsNullOrEmpty(tipID))
                tipID = name;
        }
    }
}