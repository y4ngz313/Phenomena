using System;
using UnityEngine;

namespace Y4NGZAnklager
{
    /// <summary>
    /// Turns one bone toward a point after the Animator posed it: a yaw about the bone's own up axis and a pitch
    /// about its side axis, eased and clamped by <see cref="AnklagerPresentationAim"/>. The gaze and up axes are
    /// the creature's forward and up at the bind pose, read from the skin's bind pose, so they hold whatever the
    /// import did to the bone's own axes. A frame in which the Animator did not write the bone starts from the
    /// pose it last wrote, so the turn never adds up.
    /// </summary>
    internal sealed class AnklagerBoneAim
    {
        private readonly Transform _bone;
        private readonly Vector3 _gaze;
        private readonly Vector3 _up;
        private readonly Vector3 _side;
        private float _yaw;
        private float _pitch;
        private Quaternion _animated;
        private Quaternion _written;
        private bool _wrote;

        private AnklagerBoneAim(Transform bone, Vector3 gaze, Vector3 up)
        {
            _bone = bone;
            _gaze = gaze;
            _up = up;
            _side = Vector3.Cross(up, gaze);
        }

        /// <summary>Null when the skin does not move the bone.</summary>
        internal static AnklagerBoneAim Create(Transform bone, SkinnedMeshRenderer skin, Transform root)
        {
            if (bone == null || skin == null || skin.sharedMesh == null)
                return null;

            int index = Array.IndexOf(skin.bones, bone);
            Matrix4x4[] bindPoses = skin.sharedMesh.bindposes;
            if (index < 0 || index >= bindPoses.Length)
                return null;

            // A bind pose takes the mesh's space into the bone's; the creature faces the root's forward at bind.
            Matrix4x4 meshToBone = bindPoses[index];
            Vector3 gaze = meshToBone.MultiplyVector(skin.transform.InverseTransformDirection(root.forward)).normalized;
            Vector3 up = meshToBone.MultiplyVector(skin.transform.InverseTransformDirection(root.up)).normalized;
            Vector3.OrthoNormalize(ref gaze, ref up);
            return new AnklagerBoneAim(bone, gaze, up);
        }

        /// <summary>One frame toward <paramref name="look"/>, in world space.</summary>
        internal void Aim(Vector3 look, float maxYaw, float maxPitch, float gain, float dt)
        {
            Quaternion current = _bone.localRotation;
            Quaternion animated = _wrote && current == _written ? _animated : current;
            Transform parent = _bone.parent;
            Quaternion world = (parent != null ? parent.rotation : Quaternion.identity) * animated;
            Vector3 direction = Quaternion.Inverse(world) * (look - _bone.position);
            AnklagerPresentationAim.Wanted(Vector3.Dot(direction, _gaze), Vector3.Dot(direction, _side), Vector3.Dot(direction, _up), out float wantYaw, out float wantPitch);
            AnklagerPresentationAim.Step(ref _yaw, ref _pitch, wantYaw, wantPitch, maxYaw, maxPitch, gain, dt);
            _animated = animated;
            _written = animated * Quaternion.AngleAxis(_yaw, _up) * Quaternion.AngleAxis(-_pitch, _side);
            _wrote = true;
            _bone.localRotation = _written;
        }
    }
}
