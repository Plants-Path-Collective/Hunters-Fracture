using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace PlantsPathCo.DialogueSystem
{
    /// <summary>
    /// Plays a conversation on scene load, on trigger enter or from code, without an NPC interaction.
    /// </summary>
    public class ConversationEventTrigger : MonoBehaviour
    {
        public enum ActivationMode { Manual, OnSceneReady, OnTriggerEnter }
        public enum RepeatMode { Always, OncePerRun, OnceEver }

        [SerializeField] private ConversationSO conversation;
        [SerializeField] private ActivationMode activation = ActivationMode.OnTriggerEnter;
        [SerializeField] private RepeatMode repeat = RepeatMode.OnceEver;
        [SerializeField] private bool canAbandon;

        [Tooltip("Unique ID used to remember that it was played. Required unless Repeat is Always.")]
        [SerializeField] private string id;

        private static readonly HashSet<string> playedThisRun = new();
        private bool pending;

        private string SaveKey => $"conversation_event_{id}";

        /// <summary>Call when a new run starts so OncePerRun conversations can play again.</summary>
        public static void BeginRun() => playedThisRun.Clear();

        private IEnumerator Start()
        {
            if (activation != ActivationMode.OnSceneReady) yield break;

            // Wait one frame so the SceneSetter has already set the scene's input map
            yield return null;
            Play();
        }

        private void OnTriggerEnter(Collider other)
        {
            if (activation == ActivationMode.OnTriggerEnter && other.CompareTag("Player"))
                Play();
        }

        /// <summary>Plays the conversation if its repeat rule allows it.</summary>
        public void Play()
        {
            if (pending || HasPlayed()) return;

            if (DialogueManager.Instance == null)
            {
                Debug.LogWarning($"[{nameof(ConversationEventTrigger)}] No DialogueManager found.", this);
                return;
            }

            // Set before calling Play in case it finishes immediately
            pending = true;
            if (!DialogueManager.Instance.Play(conversation, canAbandon, OnFinished))
                pending = false;
        }

        private bool HasPlayed()
        {
            if (repeat == RepeatMode.Always) return false;

            if (string.IsNullOrEmpty(id))
            {
                Debug.LogWarning($"[{nameof(ConversationEventTrigger)}] '{name}' has no ID, so it cannot be remembered.", this);
                return false;
            }

            return repeat == RepeatMode.OncePerRun ? playedThisRun.Contains(id) : PlayerPrefs.HasKey(SaveKey);
        }

        private void OnFinished(bool completed)
        {
            pending = false;
            if (!completed || string.IsNullOrEmpty(id)) return;

            if (repeat == RepeatMode.OncePerRun)
            {
                playedThisRun.Add(id);
            }
            else if (repeat == RepeatMode.OnceEver)
            {
                PlayerPrefs.SetInt(SaveKey, 1);
                PlayerPrefs.Save();
            }
        }
    }
}