using System.Collections.Generic;

namespace RomCon
{
    /// <summary>Per-connection view of the injector that remembers what is held down, so a dropped phone never leaves a key stuck.</summary>
    sealed class InputState
    {
        readonly InputInjector injector;
        readonly HashSet<int> buttons = new HashSet<int>();
        readonly HashSet<ushort> keys = new HashSet<ushort>();
        readonly object gate = new object();
        bool ended;

        public InputState(InputInjector injector)
        {
            this.injector = injector;
        }

        public void Button(int button, bool down)
        {
            lock (gate)
            {
                if (ended) return;
                if (down) buttons.Add(button); else buttons.Remove(button);
                injector.Button(button, down);
            }
        }

        public void Key(ushort vk, bool down)
        {
            lock (gate)
            {
                if (ended) return;
                if (down) keys.Add(vk); else keys.Remove(vk);
                injector.Key(vk, down);
            }
        }

        public void ReleaseAll()
        {
            lock (gate)
            {
                foreach (int b in buttons) injector.Button(b, false);
                foreach (ushort k in keys) injector.Key(k, false);
                buttons.Clear();
                keys.Clear();
            }
        }

        /// <summary>
        /// Lets go of everything for good. A press still on its way from the phone does nothing after this, so it can't be left
        /// held with nobody to release it.
        /// </summary>
        public void End()
        {
            lock (gate)
            {
                ReleaseAll();
                ended = true;
            }
        }
    }
}
