using System;
using System.Globalization;

namespace Y4NGZAnklager
{
    /// <summary>What a frame of a watch from outside the ship has to log.</summary>
    internal enum AnklagerShipWatchNote : byte
    {
        None,
        /// <summary>A behaviour starts to watch its accused in the ship.</summary>
        Start,
        /// <summary>It has stood at the ship rule's point long enough to have turned to the accused.</summary>
        Settled,
    }

    /// <summary>
    /// The two debug lines of a watch from outside the ship: one when a behaviour starts to watch its accused in
    /// the ship, one when it has stood at the ship rule's point for <see cref="SettleSeconds"/>. A watch goes on
    /// while every frame notes it with the same behaviour and accused; a frame without a note ends it.
    /// </summary>
    internal sealed class AnklagerWatcherShipWatch
    {
        /// <summary>Long enough to turn half round at the 160°/s turn rate, which takes 1.125 s.</summary>
        internal const float SettleSeconds = 1.5f;

        private int _frame = int.MinValue;
        private AnklagerState _state;
        private AnklagerActor _accused;
        private float _stood;
        private bool _settled;

        /// <param name="frame">The host's frame count; a second note in one frame is ignored.</param>
        /// <param name="standing">The Anklager stands at the ship rule's point this frame.</param>
        internal AnklagerShipWatchNote Note(int frame, AnklagerState state, AnklagerActor accused, bool standing, float dt)
        {
            if (frame == _frame)
                return AnklagerShipWatchNote.None;

            bool fresh = frame != _frame + 1 || state != _state || accused != _accused;
            _frame = frame;
            _state = state;
            _accused = accused;
            if (fresh)
            {
                _stood = 0f;
                _settled = false;
                return AnklagerShipWatchNote.Start;
            }

            _stood = standing ? _stood + Math.Max(0f, dt) : 0f;
            if (_settled || _stood < SettleSeconds)
                return AnklagerShipWatchNote.None;

            _settled = true;
            return AnklagerShipWatchNote.Settled;
        }

        internal static string StartLine(AnklagerState state, AnklagerActor accused, float pointX, float pointY, float pointZ, float distance)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0} watches {1} in the ship from outside: the ship rule's point {2}, {3:0.0} m away.",
                state, accused, Point(pointX, pointY, pointZ), distance);
        }

        /// <param name="heading">The Anklager's yaw, in degrees.</param>
        /// <param name="bearing">The yaw from the Anklager to the accused, in degrees.</param>
        internal static string SettledLine(AnklagerState state, AnklagerActor accused, float x, float y, float z, float pointDistance, float heading, float bearing)
        {
            heading = Degrees(heading);
            bearing = Degrees(bearing);
            float off = Math.Abs(Degrees(bearing - heading + 180f) - 180f);
            return string.Format(CultureInfo.InvariantCulture, "{0} stands at {1}, {2:0.0} m from the ship rule's point: heading {3:0.0}, bearing to {4} {5:0.0}, off by {6:0.0} degrees.",
                state, Point(x, y, z), pointDistance, heading, accused, bearing, off);
        }

        private static string Point(float x, float y, float z) => string.Format(CultureInfo.InvariantCulture, "({0:0.00}, {1:0.00}, {2:0.00})", x, y, z);

        /// <summary>The angle in [0, 360).</summary>
        private static float Degrees(float angle)
        {
            float wrapped = angle % 360f;
            return wrapped < 0f ? wrapped + 360f : wrapped;
        }
    }
}
