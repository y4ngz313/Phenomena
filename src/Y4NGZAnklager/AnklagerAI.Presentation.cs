using UnityEngine;

namespace Y4NGZAnklager
{
    // Presentation: every machine draws and sounds its Anklager from the snapshot; the host also sends each
    // living player its guilt state, from the first live Anklager.
    public sealed partial class AnklagerAI
    {
        private AnklagerCreatureView _view;

        /// <summary>A world one-shot at this Anklager, on this machine.</summary>
        internal void PresentationPlaySound(AnklagerSound sound, float volume, float pitch)
        {
            if (_view != null)
                _view.PlaySound(sound, volume, pitch);
        }

        partial void PresentationStart()
        {
            _view = new AnklagerCreatureView(this);
            _view.PlayArrival();
        }

        partial void PresentationUpdate(float dt)
        {
            // The view's own fault site, so one Anklager's drawing cannot stop every player's guilt messages.
            if (_view != null)
            {
                try { _view.Update(dt); }
                catch (System.Exception e) { Fault("PresentationView", e); }
            }

            if (IsServer && Live.Count > 0 && Live[0] == this)
                AnklagerLocalEffects.Instance.HostTick(this, Time.time);
        }

        partial void PresentationLateUpdate()
        {
            if (_view != null)
                _view.LateUpdate(Time.deltaTime);
        }

        partial void PresentationShutdown()
        {
            // The last Anklager leaves: every spike, judgement and hold goes, as the original's did with no Anklager.
            if (IsServer && Live.Count == 1 && Live[0] == this)
                AnklagerLocalEffects.Instance.HostReset();
            if (_view != null)
                _view.Shutdown();
            _view = null;
        }
    }
}
