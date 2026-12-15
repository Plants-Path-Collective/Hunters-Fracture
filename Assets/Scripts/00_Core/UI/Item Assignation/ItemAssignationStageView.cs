using System.Collections;
using UnityEngine;
using Unity.Cinemachine;
using Core.CombatSystem.ItemSystem;
using Core.CombatSystem.Units;

namespace Core.UI
{
    /// <summary>
    /// 3D implementation of the assignment view. Lives in its own scene, loaded additively by the controller:
    /// the party stands in a row on the stage, the screen-space HUD shows the unassigned items, and the
    /// camera moves to the hovered character while their equipped items float next to them.
    ///
    /// While shown it hides GameManager.globalVisuals and UIManager.inputsHints and restores them as they were.
    /// Needs Cinemachine 3 (Unity.Cinemachine). The stage has no camera of its own: it takes over the
    /// scene's CinemachineBrain by raising the priority of its virtual cameras.
    /// </summary>
    public class ItemAssignationStageView : ItemAssignationView
    {
        [Header("--- Stage ---")]
        [Tooltip("Where each party slot stands, left to right (same order as the party).")]
        [SerializeField] private Transform[] slotAnchors;
        [Tooltip("One per slot, same order as the anchors: the floating equipped items.")]
        [SerializeField] private StageMemberItems[] memberItems;

        [Header("--- Cameras (all start at priority 0) ---")]
        [SerializeField] private CinemachineCamera overviewCamera;
        [Tooltip("One close-up camera per slot, same order as the anchors.")]
        [SerializeField] private CinemachineCamera[] memberCameras;
        [Tooltip("Logs which camera gets which priority every time the focus changes.")]
        [SerializeField] private bool logCameraChanges;
        [SerializeField] private int overviewPriority = 11;
        [SerializeField] private int focusedPriority = 12;
        [SerializeField, Min(0f)] private float blendTime = 0.6f;
        [Tooltip("The game is frozen while this is open, so the Brain must ignore time scale.")]
        [SerializeField] private bool forceUnscaledBrain = true;

        [Header("--- Screen space ---")]
        [SerializeField] private ItemAssignationHud hud;

        private CinemachineBrain brain;
        private CinemachineBlendDefinition originalBlend;
        private bool originalIgnoreTimeScale;
        private Coroutine blendRoutine;
        private Coroutine restoreRoutine;
        private readonly System.Collections.Generic.List<GameObject> spawnedModels = new();

        private GameObject hiddenVisuals;
        private bool visualsWereActive;
        private GameObject hiddenHints;
        private bool hintsWereActive;

        private bool built;
        private ItemSO lastSelected;
        private bool isHandOver;
        private AssignFocus currentFocus = AssignFocus.Items;
        private int currentSlot = -1;

        private static CinemachineBlendDefinition CutBlend =>
            new(CinemachineBlendDefinition.Styles.Cut, 0f);

        private static void SetPriority(CinemachineCamera camera, int value)
        {
            if (camera == null) return;

            // Build the struct explicitly: a disabled priority counts as 0, so make sure it is enabled.
            PrioritySettings priority = value;
            priority.Enabled = true;
            camera.Priority = priority;
        }

        // Says why the camera would not follow the hovered character, instead of failing silently.
        private void ValidateCameras()
        {
            if (overviewCamera == null)
                Debug.LogWarning($"[{nameof(ItemAssignationStageView)}] Overview Camera is not assigned.", this);
            else if (!overviewCamera.isActiveAndEnabled)
                Debug.LogWarning($"[{nameof(ItemAssignationStageView)}] Overview Camera is disabled; the Brain ignores disabled cameras.", this);

            if (memberCameras == null || memberCameras.Length == 0)
            {
                Debug.LogWarning($"[{nameof(ItemAssignationStageView)}] 'Member Cameras' is empty: the view will stay on the overview camera.", this);
                return;
            }

            if (memberCameras.Length < slotAnchors.Length)
                Debug.LogWarning($"[{nameof(ItemAssignationStageView)}] {memberCameras.Length} member cameras for {slotAnchors.Length} slots.", this);

            for (int i = 0; i < memberCameras.Length; i++)
            {
                if (memberCameras[i] == null)
                    Debug.LogWarning($"[{nameof(ItemAssignationStageView)}] Member Cameras[{i}] is not assigned.", this);
                else if (!memberCameras[i].isActiveAndEnabled)
                    Debug.LogWarning($"[{nameof(ItemAssignationStageView)}] Member Cameras[{i}] is disabled; the Brain ignores disabled cameras.", this);
            }
        }

        // ── Lifecycle ─────────────────────────────────────────────────────────

        // The controller unloads this scene after Hide(), so this is where everything is handed back.
        private void OnDestroy()
        {
            RestoreBrain();
            RestoreWorld();
        }

        // ── ItemAssignationView ───────────────────────────────────────────────

        public override void Show()
        {
            // The scene can stay loaded between openings, so start every opening from a clean stage.
            if (restoreRoutine != null)
            {
                StopCoroutine(restoreRoutine);
                restoreRoutine = null;
            }
            ClearStage();

            HideWorld();
            TakeBrain();

            ValidateCameras();

            currentFocus = AssignFocus.Items;
            currentSlot = -1;
            ApplyCameras();

            hud.Show();

            // The first move is a cut (the stage is far from the game camera); eased moves start afterwards.
            if (blendRoutine != null) StopCoroutine(blendRoutine);
            blendRoutine = StartCoroutine(EnableBlendRoutine());
        }

        public override void Hide()
        {
            if (blendRoutine != null)
            {
                StopCoroutine(blendRoutine);
                blendRoutine = null;
            }

            // Cut back to the game camera, then give the Brain its own settings back once the cut is applied.
            // (If the scene is unloaded first, OnDestroy does the same.)
            if (brain != null)
            {
                brain.DefaultBlend = CutBlend;
                restoreRoutine = StartCoroutine(RestoreBrainRoutine());
            }

            SetPriority(overviewCamera, 0);
            if (memberCameras != null)
                foreach (CinemachineCamera cam in memberCameras) SetPriority(cam, 0);

            hud.Hide();
            RestoreWorld();
        }

        public override void Render(ItemAssignmentSession session)
        {
            isHandOver = session.IsHandOver;
            BuildStage(session);

            for (int slot = 0; slot < memberItems.Length; slot++)
                RenderMember(session, slot);

            hud.Render(session);

            lastSelected = session.IsHandOver ? null : session.Selected; // nothing is carried TO a character on hand-over
            RefreshCarried();
        }

        public override void SetHints(System.Collections.Generic.IReadOnlyList<InputHint> hints) => hud.SetHints(hints);

        public override void SetHoldProgress(float normalized) => hud.SetHoldProgress(normalized);

        public override void SetInspected(int index, ItemSO item)
        {
            // Only the hovered character's objects can be inspected.
            for (int i = 0; i < memberItems.Length; i++)
                memberItems[i].SetInspectedIndex(i == currentSlot ? index : -1);

            hud.SetInspected(item);
        }

        public override void SetFocus(AssignFocus focus, int slot)
        {
            currentFocus = focus;
            currentSlot = slot;

            ApplyCameras();
            hud.SetFocus(isHandOver ? AssignFocus.Items : focus); // keep the requested item fully visible
            RefreshCarried();
        }

        // ── Stage ─────────────────────────────────────────────────────────────

        // Spawns each member's stage model once per opening.
        private void BuildStage(ItemAssignmentSession session)
        {
            if (built) return;
            built = true;

            for (int slot = 0; slot < session.SlotCount; slot++)
            {
                AssignTarget target = session.GetTarget(slot);
                if (target == null) continue; // empty party slot

                if (slot >= slotAnchors.Length || slotAnchors[slot] == null)
                {
                    Debug.LogWarning($"[{nameof(ItemAssignationStageView)}] No slot anchor assigned for slot {slot} ('{target.Name}').", this);
                    continue;
                }

                if (target.stageModel == null)
                {
                    Debug.LogWarning($"[{nameof(ItemAssignationStageView)}] '{target.Name}' has no stageModel. " +
                                     "Assign it on that unit's UnitDefinitionSO asset.", this);
                    continue;
                }

                GameObject model = Instantiate(target.stageModel, slotAnchors[slot]);
                spawnedModels.Add(model);
                model.transform.localPosition = Vector3.zero;
                model.transform.localRotation = Quaternion.identity;

                // The game is frozen, so idle animations must run on unscaled time.
                foreach (Animator animator in model.GetComponentsInChildren<Animator>(true))
                    animator.updateMode = AnimatorUpdateMode.UnscaledTime;
            }
        }

        private void ClearStage()
        {
            foreach (GameObject model in spawnedModels)
                if (model != null) Destroy(model);

            spawnedModels.Clear();
            built = false;
        }

        private void RenderMember(ItemAssignmentSession session, int slot)
        {
            AssignTarget target = slot < session.SlotCount ? session.GetTarget(slot) : null;
            StageMemberItems member = memberItems[slot];

            member.gameObject.SetActive(target != null);
            if (target == null) return;

            member.SetName(target.Name);

            // Same list and order the controller uses to pick the inspected object.
            member.BeginItems();
            foreach ((ItemSO item, int quantity) in AssignmentStacks.Visible(session, slot))
                member.AddItem(item, quantity, session.IsHighlighted(item));
            member.EndItems();
        }

        // The camera follows a character in every focus except the item bar.
        private bool IsOnMember =>
            currentFocus != AssignFocus.Items && memberCameras != null &&
            currentSlot >= 0 && currentSlot < memberCameras.Length;

        // Only while choosing who gets the picked-up item, not while browsing the party.
        private bool IsCarrying => IsOnMember && currentFocus == AssignFocus.Characters;

        // Overview camera by default; the hovered character's camera wins while the player is choosing one.
        private void ApplyCameras()
        {
            SetPriority(overviewCamera, overviewPriority);

            if (memberCameras != null)
            {
                for (int i = 0; i < memberCameras.Length; i++)
                    SetPriority(memberCameras[i], IsOnMember && i == currentSlot ? focusedPriority : 0);
            }

            for (int i = 0; i < memberItems.Length; i++)
                memberItems[i].SetFocused(IsOnMember && i == currentSlot);

            if (logCameraChanges)
                Debug.Log($"[{nameof(ItemAssignationStageView)}] Focus {currentFocus}, slot {currentSlot}: " +
                          $"overview = {overviewPriority}, member camera " +
                          (IsOnMember ? $"{currentSlot} = {focusedPriority}" : "none"), this);
        }

        private void RefreshCarried()
        {
            for (int i = 0; i < memberItems.Length; i++)
                memberItems[i].SetCarried(IsCarrying && i == currentSlot ? lastSelected : null);
        }

        // ── Cinemachine Brain ─────────────────────────────────────────────────

        private void TakeBrain()
        {
            if (brain == null)
            {
                if (CinemachineBrain.ActiveBrainCount == 0)
                {
                    Debug.LogWarning($"[{nameof(ItemAssignationStageView)}] No CinemachineBrain in the scene.", this);
                    return;
                }

                brain = CinemachineBrain.GetActiveBrain(0);
                originalBlend = brain.DefaultBlend;
                originalIgnoreTimeScale = brain.IgnoreTimeScale;
            }

            if (forceUnscaledBrain) brain.IgnoreTimeScale = true;
            brain.DefaultBlend = CutBlend;
        }

        private void RestoreBrain()
        {
            if (brain == null) return;

            brain.DefaultBlend = originalBlend;
            brain.IgnoreTimeScale = originalIgnoreTimeScale;
            brain = null;
        }

        private IEnumerator RestoreBrainRoutine()
        {
            yield return null; // two frames so the cut back to the game camera is applied first
            yield return null;

            restoreRoutine = null;
            RestoreBrain();
        }

        private IEnumerator EnableBlendRoutine()
        {
            yield return null; // two frames so the opening cut is applied first
            yield return null;

            if (brain != null)
                brain.DefaultBlend = new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.EaseInOut, blendTime);

            blendRoutine = null;
        }

        // ── World (main scene) ────────────────────────────────────────────────

        private void HideWorld()
        {
            GameManager game = GameManager.Instance;
            hiddenVisuals = game != null ? game.globalVisuals : null;
            if (hiddenVisuals != null)
            {
                visualsWereActive = hiddenVisuals.activeSelf;
                hiddenVisuals.SetActive(false);
            }

            UIManager ui = UIManager.Instance;
            hiddenHints = ui != null ? ui.inputsHints : null;
            if (hiddenHints != null)
            {
                hintsWereActive = hiddenHints.activeSelf;
                hiddenHints.SetActive(false);
            }
        }

        // Puts both back exactly as they were (the hints may already have been off before opening).
        private void RestoreWorld()
        {
            if (hiddenVisuals != null) hiddenVisuals.SetActive(visualsWereActive);
            hiddenVisuals = null;

            if (hiddenHints != null) hiddenHints.SetActive(hintsWereActive);
            hiddenHints = null;
        }
    }
}