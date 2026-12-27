using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Codetective.Gameplay
{
    /// <summary>One synchronized transform animation for the shared visitor and
    /// any number of room props. Only the authored channels are restored when
    /// a line changes; unrelated scene/gameplay state is left alone.</summary>
    public sealed class ConsultationRoomMotionPlayer
    {
        private sealed class Target
        {
            private readonly Transform transform;
            private readonly Transform parent;
            private readonly AnimationCurve[] curves = new AnimationCurve[13];
            private readonly Vector3 position, scale, euler;
            private readonly Quaternion rotation;
            private readonly bool quaternion, angles, relativeEuler;
            private bool released;

            public Target(Transform target, IEnumerable<ConsultationMotionCurve> bindings, bool relativeEuler)
            {
                transform = target; parent = target.parent;
                this.relativeEuler = relativeEuler;
                position = target.localPosition; scale = target.localScale;
                rotation = target.localRotation; euler = target.localEulerAngles;
                foreach (ConsultationMotionCurve binding in bindings) curves[(int)binding.channel] = binding.curve;
                quaternion = curves.Skip(3).Take(4).Any(curve => curve != null);
                angles = curves.Skip(7).Take(3).Any(curve => curve != null);
            }

            private float Value(int index, float time, float fallback)
            {
                if (curves[index] == null) return fallback;
                float value = curves[index].Evaluate(time);
                return float.IsNaN(value) || float.IsInfinity(value) ? fallback : value;
            }

            public void Sample(float time)
            {
                if (!StillBound()) return;
                Vector3 p = transform.localPosition, s = transform.localScale;
                for (int i = 0; i < 3; i++)
                {
                    p[i] = Value(i, time, p[i]);
                    s[i] = Value(10 + i, time, s[i]);
                }
                if (curves[0] != null || curves[1] != null || curves[2] != null) transform.localPosition = p;
                if (curves[10] != null || curves[11] != null || curves[12] != null) transform.localScale = s;
                if (quaternion)
                {
                    // Unity's quaternion animation curves contain four scalar
                    // channels. Normalize interpolated keys before applying them.
                    var q = new Quaternion(Value(3, time, rotation.x), Value(4, time, rotation.y),
                        Value(5, time, rotation.z), Value(6, time, rotation.w));
                    transform.localRotation = Quaternion.Dot(q, q) > 0.000001f ? Quaternion.Normalize(q) : rotation;
                }
                else if (angles && relativeEuler)
                    transform.localRotation = rotation * Quaternion.Euler(Value(7, time, 0), Value(8, time, 0), Value(9, time, 0));
                else if (angles)
                    transform.localRotation = Quaternion.Euler(Value(7, time, euler.x), Value(8, time, euler.y), Value(9, time, euler.z));
            }

            public void Restore()
            {
                if (!StillBound()) return;
                Vector3 p = transform.localPosition, s = transform.localScale;
                for (int i = 0; i < 3; i++)
                {
                    if (curves[i] != null) p[i] = position[i];
                    if (curves[10 + i] != null) s[i] = scale[i];
                }
                if (curves[0] != null || curves[1] != null || curves[2] != null) transform.localPosition = p;
                if (curves[10] != null || curves[11] != null || curves[12] != null) transform.localScale = s;
                if (quaternion || angles) transform.localRotation = rotation;
            }

            private bool StillBound()
            {
                // If a player picks up a prop while the consultation is active,
                // its local coordinates now belong to a different parent. Do
                // not move it with the old scene keys or restore an old slot.
                if (transform == null || released) return false;
                if (transform.parent != parent) { released = true; return false; }
                return true;
            }
        }

        private readonly Transform room;
        private readonly List<Target> targets = new List<Target>();
        private ConsultationMotionAsset active;
        private float elapsed;
        public ConsultationMotionAsset Active => active;
        public float Elapsed => elapsed;

        public ConsultationRoomMotionPlayer(Transform room) { this.room = room; }

        // Animation paths must identify a unique child at every level. A
        // duplicate name is a setup error, not permission to animate its twin.
        public static Transform Resolve(Transform root, string path)
        {
            if (root == null || string.IsNullOrEmpty(path)) return null;
            Transform current = root;
            foreach (string segment in path.Split('/'))
            {
                if (string.IsNullOrEmpty(segment)) return null;
                Transform found = null;
                for (int i = 0; i < current.childCount; i++)
                    if (current.GetChild(i).name == segment)
                    {
                        if (found != null) return null;
                        found = current.GetChild(i);
                    }
                if (found == null) return null;
                current = found;
            }
            return current;
        }

        public bool TryPlay(ConsultationMotionAsset motion, out string error)
        {
            Stop(); error = "";
            if (motion == null || !motion.IsReady || !(motion.speed > 0) || float.IsInfinity(motion.speed))
            { error = "재생할 수 없는 상담 모션입니다: " + (motion != null ? motion.DisplayName + " " + motion.bindingError : "미지정"); return false; }
            if (motion.curves.Any(curve => curve == null || curve.curve == null || string.IsNullOrEmpty(curve.path) ||
                (int)curve.channel < 0 || (int)curve.channel > (int)ConsultationMotionChannel.ScaleZ))
            { error = "상담 모션의 변환 트랙을 확인하세요: " + motion.DisplayName; return false; }
            var pending = new List<Target>();
            foreach (var group in motion.curves.GroupBy(curve => curve.path))
            {
                Transform target = Resolve(room, group.Key);
                if (target == null) { error = "상담소에 없거나 이름이 중복된 모션 대상: " + group.Key; return false; }
                int[] channels = group.Select(curve => (int)curve.channel).ToArray();
                if (channels.Distinct().Count() != channels.Length ||
                    channels.Any(i => i >= 3 && i <= 6) && channels.Any(i => i >= 7 && i <= 9))
                { error = "중복되거나 혼합된 회전 트랙: " + group.Key; return false; }
                pending.Add(new Target(target, group, motion.relativeEuler));
            }
            targets.AddRange(pending);
            active = motion;
            Sample(0);
            return true;
        }

        public void Tick(float deltaTime)
        {
            if (active == null || !(deltaTime > 0) || float.IsInfinity(deltaTime)) return;
            float duration = active.duration;
            double next = (double)elapsed + (double)deltaTime * active.speed;
            if (active.playback == ConsultationMotionPlayback.ReturnToIdle && next >= duration) { Stop(); return; }
            elapsed = active.playback == ConsultationMotionPlayback.Loop && duration > 0 ? (float)(next % duration) :
                (float)Math.Min(duration, next);
            Sample(elapsed);
        }

        private void Sample(float time)
        { foreach (Target target in targets) target.Sample(time); }

        public void Stop()
        {
            foreach (Target target in targets) target.Restore();
            targets.Clear(); active = null; elapsed = 0;
        }
    }
}
