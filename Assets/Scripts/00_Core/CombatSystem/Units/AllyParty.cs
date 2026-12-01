using System;
using System.Collections.Generic;
using UnityEngine;

namespace Core.CombatSystem.Units
{
    /// <summary>
    /// The player's roster. The first <see cref="MaxMembers"/> entries are the active party that
    /// enters combat (index 0 = left, 1 = center, 2 = right); any extra members wait on the bench.
    /// Active slots may be empty (null entries), so a unit can stand in the right slot with the
    /// left one free. The bench never has gaps. Carried by PlayerEntity in the Overworld.
    /// Edit it only outside combat.
    /// </summary>
    [Serializable]
    public class AllyParty
    {
        /// <summary>Number of combat slots, i.e. how many members fight at once.</summary>
        public const int MaxMembers = 3;

        // Same field name as before: Unity serializes arrays and lists identically,
        // so the party already configured in the Inspector is preserved.
        [SerializeField] private List<PartyMemberData> members = new();

        /// <summary>Raised after any change in membership or order.</summary>
        public event Action OnChanged;

        /// <summary>
        /// Raw roster. Index = position: 0..<see cref="MaxMembers"/>-1 are the combat slots and may
        /// hold empty entries (null, or a member without a definition); the rest is the bench.
        /// Consumers must skip empty entries WITHOUT shifting the index, because the index is the slot.
        /// </summary>
        public IReadOnlyList<PartyMemberData> Members => members;

        /// <summary>Total real members, active and benched (empty slots are not counted).</summary>
        public int Count
        {
            get
            {
                int count = 0;
                foreach (PartyMemberData member in members)
                    if (!IsEmpty(member)) count++;

                return count;
            }
        }

        /// <summary>How many members will enter the next combat.</summary>
        public int ActiveCount
        {
            get
            {
                int count = 0;
                int limit = Mathf.Min(members.Count, MaxMembers);
                for (int i = 0; i < limit; i++)
                    if (!IsEmpty(members[i])) count++;

                return count;
            }
        }

        /// <summary>True for a null member or one without a definition (an empty slot).</summary>
        public static bool IsEmpty(PartyMemberData member) => member == null || member.definition == null;

        /// <summary>Member at this index, or null if the index is out of range or the slot is empty.</summary>
        public PartyMemberData GetMember(int index)
        {
            if (!IsValidIndex(index)) return null;

            PartyMemberData member = members[index];
            return IsEmpty(member) ? null : member;
        }

        /// <summary>True if the member at this index enters combat.</summary>
        public bool IsActive(int index) => index >= 0 && index < MaxMembers && GetMember(index) != null;

        /// <summary>True if a member using this definition is already in the roster.</summary>
        public bool Contains(UnitDefinitionSO definition)
        {
            foreach (PartyMemberData member in members)
                if (member != null && member.definition == definition) return true;

            return false;
        }

        /// <summary>
        /// Adds a member to the first free combat slot, or at the end of the bench if the party is full.
        /// Each character can appear only once.
        /// </summary>
        /// <returns>False if the member is invalid or the character is already in the roster.</returns>
        public bool TryAdd(PartyMemberData member)
        {
            if (member == null || member.definition == null) return false;
            if (Contains(member.definition)) return false;

            int gap = FirstEmptyActiveSlot();
            if (gap >= 0)
                members[gap] = member;
            else
                members.Add(member);

            OnChanged?.Invoke();
            return true;
        }

        /// <summary>
        /// Removes the member at this index. The roster always keeps at least one member.
        /// </summary>
        public bool TryRemoveAt(int index)
        {
            if (GetMember(index) == null || Count <= 1) return false;

            members.RemoveAt(index);
            Normalize();
            OnChanged?.Invoke();
            return true;
        }

        /// <summary>Moves a member to another position, shifting the ones in between.</summary>
        public bool TryMove(int from, int to)
        {
            if (!IsValidIndex(from) || !IsValidIndex(to) || from == to) return false;

            PartyMemberData member = members[from];
            members.RemoveAt(from);
            members.Insert(to, member);
            Normalize();
            OnChanged?.Invoke();
            return true;
        }

        /// <summary>Swaps two members (also works between an active slot and the bench).</summary>
        public bool TrySwap(int a, int b)
        {
            if (!IsValidIndex(a) || !IsValidIndex(b) || a == b) return false;

            (members[a], members[b]) = (members[b], members[a]);
            Normalize();
            OnChanged?.Invoke();
            return true;
        }

        /// <summary>
        /// Puts the member at <paramref name="from"/> into a combat slot. If the slot is occupied
        /// the two swap; if it is empty (even beyond the current roster size) the member just moves
        /// there and leaves its old slot empty (or removes it from the bench).
        /// </summary>
        public bool TryPlaceInSlot(int from, int slot)
        {
            if (GetMember(from) == null) return false;
            if (slot < 0 || slot >= MaxMembers || from == slot) return false;

            while (members.Count <= slot)
                members.Add(null);

            (members[from], members[slot]) = (members[slot], members[from]);
            Normalize();
            OnChanged?.Invoke();
            return true;
        }

        private int FirstEmptyActiveSlot()
        {
            int limit = Mathf.Min(members.Count, MaxMembers);
            for (int i = 0; i < limit; i++)
                if (IsEmpty(members[i])) return i;

            return -1;
        }

        /// <summary>Keeps the invariants: no gaps on the bench and no trailing empty entries.</summary>
        private void Normalize()
        {
            for (int i = members.Count - 1; i >= MaxMembers; i--)
                if (IsEmpty(members[i])) members.RemoveAt(i);

            while (members.Count > 0 && IsEmpty(members[members.Count - 1]))
                members.RemoveAt(members.Count - 1);
        }

        private bool IsValidIndex(int index) => index >= 0 && index < members.Count;
    }
}