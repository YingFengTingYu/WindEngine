using WindEngine.UI.Core;

namespace WindEngine.UI.Input
{
    // PointerId remains compatible with int-based controls. TouchId identifies the host contact.
    internal sealed class UiTouchContacts
    {
        internal readonly record struct Contact(UiRoot Root, int PointerId, bool IsPrimary, int Sequence);
        private readonly Dictionary<long, Contact> active = new();
        private int sequence;

        internal bool Contains(long id) => active.ContainsKey(id);
        internal bool TryGet(long id, out Contact contact) => active.TryGetValue(id, out contact);
        internal bool End(long id, out Contact contact) => active.Remove(id, out contact);
        internal void Clear() => active.Clear();

        internal Contact Begin(long id, UiRoot root)
        {
            int pointer = id is >= int.MinValue and <= int.MaxValue ? (int)id : int.MaxValue;
            while (InUse(pointer))
            {
                pointer = unchecked(pointer - 1);
            }

            var contact = new Contact(root, pointer, active.Count == 0, ++sequence);
            active.Add(id, contact);
            return contact;
        }

        private bool InUse(int pointer)
        {
            foreach (var contact in active.Values)
            {
                if (contact.PointerId == pointer) return true;
            }
            return false;
        }

        internal void Detach(UiRoot root)
        {
            foreach (var (id, contact) in active)
            {
                if (contact.Root == root) active.Remove(id);
            }
        }

        internal void CancelAll()
        {
            HashSet<UiRoot> roots = new();
            foreach (var contact in active.Values)
            {
                if (contact.Root != null) roots.Add(contact.Root);
            }

            active.Clear();
            foreach (var root in roots) root.TouchesCanceled();
        }
    }
}
