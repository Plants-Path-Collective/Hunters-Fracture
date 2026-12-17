using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;
using Core.UI.Hints;

public class InputEvent : MonoBehaviour
{
    public enum InputType
    {
        KeyboardMouse,
        Gamepad,
        NintendoGamepad,
        XboxGamepad,
        PlayStationGamepad,
        OtherGamepad
    }

    [Header("Optional Sprite Change")]
    [SerializeField] private Image targetImage;
    [SerializeField] private Sprite gamepadSprite;
    [SerializeField] private Sprite nintendoSprite;
    [SerializeField] private Sprite xboxGamepadSprite;
    [SerializeField] private Sprite playStationGamepadSprite;
    [SerializeField] private Sprite keyboardMouseSprite;

    private static int activeListenerCount;
    public static event Action<InputType> InputTypeChanged;

    public static InputType CurrentInputType { get; private set; } = InputType.KeyboardMouse;

    private void OnEnable()
    {
        InputTypeChanged += HandleInputTypeChanged;
        RegisterListener();
        UpdateSprite(CurrentInputType);
    }

    private void OnDisable()
    {
        InputTypeChanged -= HandleInputTypeChanged;
        UnregisterListener();
    }

    /// <summary>Overrides the prefab sprites, for hints that use a different action.</summary>
    public void SetSprites(InputGlyphs glyphs)
    {
        keyboardMouseSprite = glyphs.keyboardMouse;
        gamepadSprite = glyphs.gamepad;
        xboxGamepadSprite = glyphs.xbox;
        playStationGamepadSprite = glyphs.playStation;
        nintendoSprite = glyphs.nintendo;
        UpdateSprite(CurrentInputType);
    }

    private static void DetectInputType(InputEventPtr eventPtr, InputDevice device)
    {
        if (!eventPtr.IsA<StateEvent>() && !eventPtr.IsA<DeltaStateEvent>())
            return;

        // Ignore stick drift and idle reports: require a real actuation.
        bool actuated = false;
        foreach (InputControl _ in eventPtr.EnumerateChangedControls(device, 0.2f))
        {
            actuated = true;
            break;
        }
        if (!actuated)
            return;

        InputType inputType;
        if (device is Gamepad gamepad)
            inputType = GetGamepadInputType(gamepad);
        else if (device is Keyboard || device is Mouse)
            inputType = InputType.KeyboardMouse;
        else
            return;

        if (inputType == CurrentInputType)
            return;

        CurrentInputType = inputType;
        InputTypeChanged?.Invoke(inputType);
    }

    private void HandleInputTypeChanged(InputType inputType)
    {
        UpdateSprite(inputType);
    }

    private void UpdateSprite(InputType inputType)
    {
        if (targetImage == null)
            return;

        Sprite sprite = inputType switch
        {
            InputType.XboxGamepad => xboxGamepadSprite != null ? xboxGamepadSprite : gamepadSprite,
            InputType.NintendoGamepad => nintendoSprite != null ? nintendoSprite : gamepadSprite,
            InputType.PlayStationGamepad => playStationGamepadSprite != null
                ? playStationGamepadSprite
                : gamepadSprite,
            InputType.Gamepad or InputType.OtherGamepad => gamepadSprite,
            _ => keyboardMouseSprite
        };

        targetImage.sprite = sprite;
    }

    private static bool IsGamepad(InputType inputType)
    {
        return inputType != InputType.KeyboardMouse;
    }

    private static InputType GetGamepadInputType(Gamepad gamepad)
    {
        string description = string.Join(" ",
            gamepad.description.manufacturer,
            gamepad.description.product,
            gamepad.description.interfaceName,
            gamepad.displayName,
            gamepad.GetType().Name);

        if (ContainsAny(description, "PlayStation", "DualShock", "DualSense", "Sony"))
            return InputType.PlayStationGamepad;

        if (ContainsAny(description, "Xbox", "XInput", "Microsoft"))
            return InputType.XboxGamepad;

        if (ContainsAny(description, "Nintendo", "switch", "joy-con", "pro controller"))
            return InputType.NintendoGamepad;

        return InputType.OtherGamepad;
    }

    private static bool ContainsAny(string value, params string[] terms)
    {
        foreach (string term in terms)
        {
            if (value.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0)
                return true;
        }

        return false;
    }

    /// <summary>Ref-counted: input-device detection runs while at least one listener is registered.</summary>
    public static void RegisterListener()
    {
        if (activeListenerCount++ == 0)
            UnityEngine.InputSystem.InputSystem.onEvent += DetectInputType;
    }

    public static void UnregisterListener()
    {
        if (activeListenerCount > 0 && --activeListenerCount == 0)
            UnityEngine.InputSystem.InputSystem.onEvent -= DetectInputType;
    }
}