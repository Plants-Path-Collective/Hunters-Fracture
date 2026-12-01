using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Core.CombatSystem.Units;

namespace Core.UI.Beeper
{
    [RequireComponent(typeof(Button))]
    public class MiniPartySlot : MonoBehaviour
    {
        [SerializeField] private Image portrait;
        [SerializeField] private TMP_Text unitName;

        public COMBAT_SLOT? Slot { get; private set; }

        public PartyMemberData Member { get; private set; }

        public void Bind(PartyMemberData member, COMBAT_SLOT? slot,
                 Action<MiniPartySlot> onPressed)
        {
            Member = member;
            Slot = slot;
            
            portrait.sprite  = member.definition.portrait;
            portrait.enabled = portrait.sprite != null;
            unitName.text    = member.definition.unitName;

            Button button = GetComponent<Button>();
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(() => onPressed?.Invoke(this));
        }
    }
}