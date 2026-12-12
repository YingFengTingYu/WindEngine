using System;
using System.Collections.Generic;

namespace WindEngine.UI.Core
{
    internal static class UiScreenControllerRegistry
    {
        private static readonly HashSet<UiScreenController> controllers = [];
        public static event Action<UiScreenController> ControllerAdded;
        public static event Action<UiScreenController> ControllerRemoved;
        public static UiScreenController[] GetSnapshot()
        {
            UiScreenController[] snapshot = new UiScreenController[controllers.Count];
            controllers.CopyTo(snapshot);
            return snapshot;
        }

        public static void Register(UiScreenController controller)
        {
            if (controller != null && controllers.Add(controller))
            {
                ControllerAdded?.Invoke(controller);
            }
        }

        public static void Unregister(UiScreenController controller)
        {
            if (controller != null && controllers.Remove(controller))
            {
                ControllerRemoved?.Invoke(controller);
            }
        }
    }
}
