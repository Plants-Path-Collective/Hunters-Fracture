using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Core.Clock;
using Core.UI;
using Core.CombatSystem.ItemSystem;
using Core.CombatSystem.Backpack;

namespace Core.Shop
{
    public class ShopController : MonoBehaviour
    {
        public static ShopController Instance;

        private enum State { Closed, Browsing, Confirming, Assigning }

        // The stage of the vendor that is open right now (each vendor has its own).
        private ShopStage stage;

        [Header("Input (reads InputManager UI map: Navigate / Confirm / CancelBack)")]
        [Tooltip("How far the stick must be pushed to count as a direction.")]
        [SerializeField, Range(0.2f, 0.9f)] private float navigateThreshold = 0.5f;
        [Tooltip("Seconds before the cursor starts auto-repeating while a direction is held.")]
        [SerializeField] private float firstRepeatDelay = 0.4f;
        [Tooltip("Seconds between auto-repeated cursor moves while a direction is held.")]
        [SerializeField] private float repeatDelay = 0.15f;

        [Header("HUD: main panel")]
        [Tooltip("Root of the shop HUD (Canvas or a panel under it). Hidden while the shop is closed.")]
        [SerializeField] private GameObject hudRoot;
        [Tooltip("Shop name (ShopCatalogSO.ShopName), shown as the panel header.")]
        [SerializeField] private TMP_Text shopTitle;
        [Tooltip("The player's current pesos. Updates live when the balance changes.")]
        [SerializeField] private TMP_Text balance;
        [Tooltip("Feedback line: 'Bought X!', 'Not enough pesos.', 'Sold out.', etc. Cleared when the cursor moves.")]
        [SerializeField] private TMP_Text status;
        [Tooltip("Name of the article under the cursor.")]
        [SerializeField] private TMP_Text detailName;
        [Tooltip("Description of the article under the cursor.")]
        [SerializeField] private TMP_Text detailDesc;
        [Tooltip("Price of the article under the cursor, formatted in Chilean pesos.")]
        [SerializeField] private TMP_Text detailPrice;
        [Tooltip("Remaining stock ('Stock: 3' / 'Sold out'). Empty when the stock is unlimited.")]
        [SerializeField] private TMP_Text detailStock;
        [Tooltip("Price text color when the player can pay for the selected article.")]
        [SerializeField] private Color affordableColor = Color.white;
        [Tooltip("Price text color when the player can't afford the selected article.")]
        [SerializeField] private Color unaffordableColor = new(1f, 0.35f, 0.35f, 1f);

        [Header("HUD: confirmation")]
        [Tooltip("Yes/No panel. Hidden by default; shown when the player accepts on an article.")]
        [SerializeField] private GameObject confirmPanel;
        [Tooltip("Question text, e.g. 'Buy Potion for $ 1.500?'. Filled in by the controller.")]
        [SerializeField] private TMP_Text confirmText;
        [Tooltip("Optional: lets the mouse click 'Yes' to confirm the purchase.")]
        [SerializeField] private Button yesButton;
        [Tooltip("Optional: lets the mouse click 'No' to cancel the purchase.")]
        [SerializeField] private Button noButton;
        [Tooltip("Which answer is highlighted when the confirmation opens. Off = No (safer against accidental buys).")]
        [SerializeField] private bool defaultToYes = false;

        [Header("Clock")]
        [Tooltip("Pause the game clock while the shop is open.")]
        [SerializeField] private bool pauseClockWhileOpen = true;
        [Tooltip("Pause reason held on the GameClock while the shop is open.")]
        [SerializeField] private CLOCK_PAUSE_REASON pauseReason = CLOCK_PAUSE_REASON.Menu;

        [Header("Hooks (extra things to do on open / close)")]
        [Tooltip("Raised when the shop opens. The input map switch and the clock pause are already handled.")]
        [SerializeField] private UnityEvent onOpened;
        [Tooltip("Raised when the shop closes. Undo what onOpened did.")]
        [SerializeField] private UnityEvent onClosed;

        private static readonly CultureInfo Clp = new("es-CL");

        private readonly Dictionary<ShopCatalogSO, ShopService> services = new();
        private ClockPauseHandle clockPause;

        // Map we switched away from (kept here, not in InputManager's single PushUIMap slot, so other UIs can't overwrite it).
        private INPUTACTION_MAP previousMap;
        private bool mapSwitched;

        private ShopService service;
        private ShopDisplaySlot current;
        private State state = State.Closed;
        private bool confirmYes;

        private bool navHeld;
        private float nextNavTime;
        private float inputBlockedUntil;

        public bool IsOpen { get; private set; }
        public static Action<bool> Toggled;

        /// <summary>Raised after an item/consumable was bought and delivered.</summary>
        public event Action<IShopProduct> ItemPurchased;

        // ── Lifecycle ─────────────────────────────────────────────────────────

        private void Awake()
        {
            if (Instance != null)
            {
                Destroy(this);
                return;
            }

            Instance = this;
            clockPause = new ClockPauseHandle(pauseReason);

            if (AnyNull(hudRoot, shopTitle, balance, status,
                        detailName, detailDesc, detailPrice, detailStock, confirmPanel, confirmText))
            {
                Debug.LogError($"[{nameof(ShopController)}] Missing references in the inspector.", this);
            }

            hudRoot.SetActive(false);
            confirmPanel.SetActive(false);
        }

        private void OnEnable()
        {
            if (yesButton != null) yesButton.onClick.AddListener(OnYesClicked);
            if (noButton != null) noButton.onClick.AddListener(OnNoClicked);
        }

        private void OnDisable()
        {
            if (yesButton != null) yesButton.onClick.RemoveListener(OnYesClicked);
            if (noButton != null) noButton.onClick.RemoveListener(OnNoClicked);
            Unsubscribe();
            RestoreMap();
            clockPause?.Set(false);
        }

        private static bool AnyNull(params UnityEngine.Object[] objects)
        {
            foreach (var o in objects)
                if (o == null) return true;
            return false;
        }

        // ── Open / close ──────────────────────────────────────────────────────

        /// <summary>Opens the shop on the ShopStage whose catalog matches.</summary>
        public void Open(ShopCatalogSO catalog) => Open(catalog, ShopStage.Find(catalog));

        /// <summary>Opens the shop on an explicit stage (e.g. a vendor that holds its own stage reference).</summary>
        public void Open(ShopCatalogSO catalog, ShopStage vendorStage)
        {
            if (catalog == null) return;

            if (hudRoot == null)
            {
                Debug.LogError($"[{nameof(ShopController)}] Not initialized. Is this the scene instance, and are the HUD references set?", this);
                return;
            }

            if (vendorStage == null)
            {
                Debug.LogError($"[{nameof(ShopController)}] No active ShopStage found for catalog '{catalog.name}'. " +
                               "Put a ShopStage in the scene and assign this catalog to it.", this);
                return;
            }

            if (stage != null && stage != vendorStage) stage.Show(false); // switching stages while open
            stage = vendorStage;

            bool wasOpen = IsOpen;
            Unsubscribe();

            int stamp = ShopService.CurrentClockStamp();
            if (!services.TryGetValue(catalog, out service) || service.ClockStamp != stamp)
            {
                service = new ShopService(catalog);
                services[catalog] = service;
            }

            GameManager.Instance.PesosChanged += OnPesosChanged;

            var slots = stage.Build(service.Entries);
            shopTitle.text = catalog.ShopName;
            status.text = slots.Count == 0 ? "Nothing for sale." : string.Empty;

            current = slots.Count > 0 ? slots[0] : null;
            stage.Select(current);

            HideConfirm();
            hudRoot.SetActive(true);
            stage.Show(true);
            RefreshAll();

            state = State.Browsing;
            IsOpen = true;

            if (!wasOpen)
            {
                EnterShopMap();
                if (pauseClockWhileOpen) clockPause.Set(true);
                inputBlockedUntil = Time.unscaledTime + 0.15f; // ignore the press that opened the shop
                onOpened?.Invoke();
            }

            Toggled?.Invoke(true);
        }

        public void Close()
        {
            if (!IsOpen) return;

            Unsubscribe();
            RestoreMap();
            clockPause.Set(false);
            HideConfirm();
            hudRoot.SetActive(false);
            if (stage != null) stage.Show(false);

            state = State.Closed;
            IsOpen = false;

            onClosed?.Invoke();
            Toggled?.Invoke(false);
        }

        /// <summary>Forces every shop to re-roll its items and stock (dev console).</summary>
        public void ResetStock()
        {
            ShopCatalogSO currentCatalog = IsOpen && service != null ? service.Catalog : null;
            services.Clear();
            if (currentCatalog != null) Open(currentCatalog);
        }

        private void Unsubscribe()
        {
            if (GameManager.Instance != null) GameManager.Instance.PesosChanged -= OnPesosChanged;
        }

        // ── Input ─────────────────────────────────────────────────────────────

        // Switches to the UI map, remembering the map that was active to restore it on close.
        private void EnterShopMap()
        {
            var input = InputManager.Instance;
            if (input == null || mapSwitched) return;

            if (input.CurrentMap == INPUTACTION_MAP.UI) return; // already on UI: nothing to switch or restore

            previousMap = input.CurrentMap;
            mapSwitched = true;
            input.ChangeActionMap(INPUTACTION_MAP.UI);
        }

        private void RestoreMap()
        {
            navHeld = false;
            if (!mapSwitched) return;

            mapSwitched = false;
            if (InputManager.Instance != null) InputManager.Instance.ChangeActionMap(previousMap);
        }

        private void Update()
        {
            if (!IsOpen || InputManager.Instance == null || Time.unscaledTime < inputBlockedUntil) return;

            var ui = InputManager.Instance.UI;
            bool navigated = ReadNavigation(ui.Navigate, out Vector2Int dir);
            bool submitted = ui.Confirm.WasPressedThisFrame();
            bool cancelled = ui.CancelBack.WasPressedThisFrame();

            switch (state)
            {
                case State.Browsing:
                    if (navigated) MoveSelection(dir);
                    if (submitted) AskToBuy();
                    else if (cancelled) Close();
                    break;

                case State.Confirming:
                    if (navigated) SetConfirmChoice(!confirmYes); // two answers: any direction flips
                    if (submitted) { if (confirmYes) ConfirmPurchase(); else HideConfirm(); }
                    else if (cancelled) HideConfirm();
                    break;
            }
        }

        // Stick / D-pad -> one step per push, then auto-repeat while held.
        private bool ReadNavigation(InputAction navigate, out Vector2Int dir)
        {
            dir = Vector2Int.zero;
            Vector2 v = navigate.ReadValue<Vector2>();

            if (v.sqrMagnitude < navigateThreshold * navigateThreshold)
            {
                navHeld = false;
                return false;
            }

            float now = Time.unscaledTime;
            if (!navHeld)
            {
                navHeld = true;
                nextNavTime = now + firstRepeatDelay;
            }
            else if (now < nextNavTime) return false;
            else nextNavTime = now + repeatDelay;

            dir = Mathf.Abs(v.x) > Mathf.Abs(v.y)
                ? new Vector2Int(v.x > 0f ? 1 : -1, 0)
                : new Vector2Int(0, v.y > 0f ? 1 : -1);
            return true;
        }

        // ── Browsing ──────────────────────────────────────────────────────────

        private void MoveSelection(Vector2Int dir)
        {
            if (current == null) return;

            var next = stage.FindNeighbor(current, dir);
            if (next == current) return;

            current = next;
            stage.Select(current);
            status.text = string.Empty;
            RefreshDetail();
        }

        private void AskToBuy()
        {
            if (current == null) return;

            var entry = current.Entry;
            if (service.GetStock(entry) == 0)
            {
                status.text = "Sold out.";
                return;
            }

            if (!service.CanAfford(entry))
            {
                status.text = "Not enough pesos.";
                return;
            }

            confirmText.text = $"Buy {entry.Product.DisplayName} for {FormatPesos(entry.Price)}?";
            confirmPanel.SetActive(true);
            SetConfirmChoice(defaultToYes);
            state = State.Confirming;
        }

        private void SetConfirmChoice(bool yes)
        {
            confirmYes = yes;
            Highlight(yesButton, yes);
            Highlight(noButton, !yes);
        }

        private void Highlight(Button button, bool selected)
        {
            if (button == null || button.targetGraphic == null) return;

            ColorBlock colors = button.colors;
            Color tint = selected ? colors.selectedColor : colors.normalColor;

            button.targetGraphic.CrossFadeColor(
                tint * colors.colorMultiplier, colors.fadeDuration, true, true);
        }
        
        private void HideConfirm()
        {
            confirmPanel.SetActive(false);
            if (state == State.Confirming) state = State.Browsing;
        }

        private void OnYesClicked()
        {
            if (state == State.Confirming) ConfirmPurchase();
        }

        private void OnNoClicked()
        {
            if (state == State.Confirming) HideConfirm();
        }

        // ── Buying ────────────────────────────────────────────────────────────

        private void ConfirmPurchase()
        {
            var entry = current.Entry;
            HideConfirm();

            // Items go through the assignment UI: don't take the money if it can't open.
            if (entry.Product is ItemSO)
            {
                var assignation = ItemAssignationController.Instance;
                if (assignation == null || assignation.IsOpen)
                {
                    status.text = "Can't buy right now.";
                    return;
                }
            }

            var s = service;
            PURCHASE_RESULT result = s.TryPurchase(entry);

            if (result != PURCHASE_RESULT.Success)
            {
                status.text = result switch
                {
                    PURCHASE_RESULT.NotEnoughPesos => "Not enough pesos.",
                    PURCHASE_RESULT.OutOfStock => "Out of stock.",
                    _ => "Something went wrong."
                };
                RefreshAll();
                return;
            }

            if (!Deliver(s, entry))
            {
                s.Refund(entry);
                status.text = "Couldn't deliver the item. You were refunded.";
                RefreshAll();
                return;
            }

            status.text = $"Bought {entry.Product.DisplayName}!";
            ItemPurchased?.Invoke(entry.Product);
            RefreshAll();
        }

        private bool Deliver(ShopService s, ShopEntry entry)
        {
            switch (entry.Product)
            {
                case ItemSO item:
                    // Give the original map back first, so the assignment UI saves/restores that one
                    // and not the shop's UI map.
                    RestoreMap();

                    bool opened = ItemAssignationController.TryOpen(
                        new[] { item },
                        leftover =>
                        {
                            // Only possible with allowLeaveItems on: the player left without taking it.
                            bool refunded = leftover.Count > 0;
                            if (refunded) s.Refund(entry);
                            StartCoroutine(ResumeAfterAssignation(refunded));
                        });

                    // The shop stays open (stage, clock pause, hidden player); only its HUD steps aside.
                    if (opened)
                    {
                        state = State.Assigning;
                        hudRoot.SetActive(false);
                    }
                    else EnterShopMap(); // failed: we're refunded and still in the shop
                    return opened;

                case ConsumableSO consumable:
                    if (PartyBackpack.Instance == null) return false; // triggers the refund
                    PartyBackpack.Instance.AddConsumable(consumable, 1);
                    return true;

                default:
                    return false;
            }
        }

        // Waits a frame so the assignment UI finishes restoring its input map before the shop takes it back.
        private IEnumerator ResumeAfterAssignation(bool refunded)
        {
            yield return null;
            if (!IsOpen || state != State.Assigning) yield break; // closed or reopened meanwhile

            state = State.Browsing;
            EnterShopMap();
            hudRoot.SetActive(true);
            if (refunded) status.text = "Item not taken. You were refunded.";
            RefreshAll();
            inputBlockedUntil = Time.unscaledTime + 0.15f; // ignore the press that closed the assignment UI
        }

        // ── HUD ───────────────────────────────────────────────────────────────

        private void OnPesosChanged(float _) => RefreshAll();

        private void RefreshAll()
        {
            RefreshBalance();
            stage.RefreshSlots(service);
            RefreshDetail();
        }

        private void RefreshBalance() => balance.text = FormatPesos(GameManager.Instance.Pesos);

        private void RefreshDetail()
        {
            if (current == null)
            {
                detailName.text = string.Empty;
                detailDesc.text = string.Empty;
                detailPrice.text = string.Empty;
                detailStock.text = string.Empty;
                return;
            }

            var entry = current.Entry;
            detailName.text = entry.Product.DisplayName;
            detailDesc.text = entry.Product.Description;
            detailPrice.text = FormatPesos(entry.Price);
            detailPrice.color = service.CanAfford(entry) ? affordableColor : unaffordableColor;
            detailStock.text = StockText(service.GetStock(entry));
        }

        private static string StockText(int stock) =>
            stock < 0 ? string.Empty : stock == 0 ? "0" : $"× {stock}";

        private static string FormatPesos(float amount) => "$ " + amount.ToString("N0", Clp);
    }
}