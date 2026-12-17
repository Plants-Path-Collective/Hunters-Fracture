using UnityEngine;

namespace Core.UI.Hints
{
    /// <summary>Icons for one action, per input device family.</summary>
    [CreateAssetMenu(menuName = "UI/Input Glyphs")]
    public class InputGlyphs : ScriptableObject
    {
        public Sprite keyboardMouse;
        public Sprite gamepad;
        public Sprite xbox;
        public Sprite playStation;
        public Sprite nintendo;
    }
}