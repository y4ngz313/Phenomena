using Unity.Netcode;
using UnityEngine;

namespace Y4NGZBoiledOne
{
    /// <summary>
    /// One door's hold on this machine, on the door's own object: the first Boiled One to hold it
    /// shuts it, the door stays shut every frame while held, and the last one to let go lifts the
    /// hold. A regular door's triggers refuse players while held; a big door's picture writes are
    /// blocked and the last one is shown at release.
    /// </summary>
    internal sealed class BoiledOneDoorHold : MonoBehaviour
    {
        private readonly BoiledOneDoorHoldState _state = new BoiledOneDoorHoldState();
        // Null for a big door.
        private DoorLock _door;
        private AnimatedObjectTrigger _picture;
        // True while the hold writes the picture itself, so the picture prefix lets it through.
        private bool _writing;

        /// <summary>
        /// The door's hold, added on first use. Null unless the behaviour is a regular door or a
        /// big door with an animated trigger on its own object.
        /// </summary>
        internal static BoiledOneDoorHold For(NetworkBehaviour door)
        {
            if (door == null)
                return null;
            if (door.TryGetComponent(out BoiledOneDoorHold hold))
                return hold;
            DoorLock regular = door as DoorLock;
            if (regular == null && !(door is TerminalAccessibleObject terminal && terminal.isBigDoor))
                return null;
            if (!door.TryGetComponent(out AnimatedObjectTrigger picture))
                return null;

            hold = door.gameObject.AddComponent<BoiledOneDoorHold>();
            hold._door = regular;
            hold._picture = picture;
            hold.enabled = false;
            return hold;
        }

        internal static bool IsHeld(Component door)
            => door.TryGetComponent(out BoiledOneDoorHold hold) && hold._state.Held;

        // A vanilla write to a held door's picture: remembered for the release and blocked.
        internal static bool BlocksPicture(AnimatedObjectTrigger picture, bool setTo)
            => picture.TryGetComponent(out BoiledOneDoorHold hold) && !hold._writing && hold._state.Intercept(setTo);

        internal void Acquire()
        {
            if (!_state.Acquire(_picture.boolValue))
                return;
            if (_door != null)
            {
                Refuse(_door.doorTrigger);
                Refuse(_door.doorTriggerB);
            }
            enabled = true;
            Shut();
        }

        // The door is not reopened: players open it themselves.
        internal void Release()
        {
            if (!_state.Release())
                return;
            enabled = false;
            if (_door != null)
            {
                bool usable = BoiledOneDoorHoldState.RegularDoorUsable(_door.isLocked);
                SetUsable(_door.doorTrigger, usable);
                SetUsable(_door.doorTriggerB, usable);
            }
            else if (_picture.boolValue != _state.ShownOpenAtRelease)
            {
                Write(_state.ShownOpenAtRelease);
            }
        }

        // Runs only while held: shuts whatever opened the door since the last frame.
        private void Update() => Shut();

        private void Shut()
        {
            if (!_picture.boolValue)
                return;
            Write(false);
            if (_door != null)
                _door.SetDoorAsOpen(false);
        }

        private void Write(bool open)
        {
            _writing = true;
            try
            {
                _picture.SetBoolOnClientOnly(open);
            }
            finally
            {
                _writing = false;
            }
        }

        private static void Refuse(InteractTrigger trigger)
        {
            if (trigger == null)
                return;
            trigger.interactable = false;
            trigger.disabledHoverTip = BoiledOneDoorTuning.HeldTip;
        }

        private static void SetUsable(InteractTrigger trigger, bool usable)
        {
            if (trigger != null)
                trigger.interactable = usable;
        }
    }
}
