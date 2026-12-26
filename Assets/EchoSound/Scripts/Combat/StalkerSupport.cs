using UnityEngine;

namespace EchoSound.Combat
{
    /// <summary>Keeps the lead hand and both feet planted in world space while the body passes over them.</summary>
    internal sealed class StalkerSupport
    {
        // The imported skeleton faces +Z in the controller frame. The long
        // arm and the leg named .L are both on the negative X side.
        private const float LeftSide = -1f, RightSide = 1f;
        private readonly Transform root, pelvis, chest, shoulder, elbow, palm, index, middle, ring, outer;
        private readonly Transform freeShoulder, freeHand;
        private readonly Limb left, right;
        private readonly Contact handContact = new Contact();
        private readonly RaycastHit[] groundHits = new RaycastHit[12];

        private sealed class Contact
        {
            public bool Planted, HasAnchor;
            public Vector3 Anchor;
        }

        private sealed class Limb
        {
            public Transform Upper, Lower, End, Toe;
            public readonly Contact Contact = new Contact();
        }

        public StalkerSupport(Transform root, Animator skeleton)
        {
            this.root = root;
            var bones = skeleton.GetComponentsInChildren<Transform>(true);
            Transform Bone(string name) => System.Array.Find(bones, bone => bone.name == name);
            Limb Leg(string side) => new Limb
            {
                Upper = Bone("Thigh." + side), Lower = Bone("Shin." + side),
                End = Bone("Foot." + side), Toe = Bone("Toe." + side)
            };
            pelvis = Bone("Pelvis");
            chest = Bone("Chest");
            shoulder = Bone("UpperArm.L");
            elbow = Bone("Forearm.L");
            palm = Bone("Hand.L");
            index = Bone("Digit0.L");
            middle = Bone("Digit1.L");
            ring = Bone("Digit2.L");
            outer = Bone("Digit3.L");
            freeShoulder = Bone("UpperArm.R");
            freeHand = Bone("Hand.R");
            left = Leg("L");
            right = Leg("R");
        }

        public bool Ready => pelvis != null && chest != null && shoulder != null && elbow != null &&
            palm != null && index != null && middle != null && ring != null && outer != null && HasLeg(left) && HasLeg(right);
        public Vector3 PalmPosition => middle != null ? Vector3.Lerp(palm.position, middle.position, .72f) : root.position;

        public void Recoil(float remaining)
        {
            if (remaining <= 0f) return;
            float recoil = Mathf.Sin((1f - remaining) * Mathf.PI);
            chest.rotation = Quaternion.AngleAxis(-35f * recoil, root.right) *
                Quaternion.AngleAxis(20f * recoil, root.up) * chest.rotation;
            shoulder.rotation = Quaternion.AngleAxis(-42f * recoil, root.up) * shoulder.rotation;
            elbow.rotation = Quaternion.AngleAxis(46f * recoil, root.right) * elbow.rotation;
            palm.rotation = Quaternion.AngleAxis(-24f * recoil, root.right) * palm.rotation;
        }

        private static bool HasLeg(Limb leg) =>
            leg.Upper != null && leg.Lower != null && leg.End != null && leg.Toe != null;

        public void Pose(float stride, float movement, float speed, float cycleDistance, float reach,
            Vector3 grabTarget, bool slam, StalkerController brain)
        {
            Vector3 outward = root.right * LeftSide;
            if (movement <= .015f)
            {
                handContact.HasAnchor = left.Contact.HasAnchor = right.Contact.HasAnchor = false;
                handContact.Planted = left.Contact.Planted = right.Contact.Planted = false;
            }
            else
            {
                float phase = Mathf.Repeat(stride + .84f, 1f);
                float load = Ease(.04f, .22f, phase) * (1f - Ease(.47f, .65f, phase));
                float run = Mathf.InverseLerp(2f, 4.8f, speed);
                pelvis.position += movement * (root.forward * (.08f + .07f * load) +
                    outward * (.035f + .046f * load) - Vector3.up * (.24f + .07f * load));
                chest.rotation = Quaternion.AngleAxis(movement * (17f + 10f * load), root.right) * chest.rotation;
                float stance = Mathf.Lerp(.56f, .47f, run);
                const float wristClearance = .231f;
                Vector3 wrist = Step(handContact, phase, stance, LeftSide * .58f, .29f, cycleDistance, wristClearance,
                    Mathf.Lerp(.23f, .32f, run), out bool palmDown);
                float swing = Ease(stance, stance + .14f, phase) * (1f - Ease(.85f, 1f, phase));
                wrist += outward * (.115f * swing);
                // Release a trailing anchor on a tight turn before the wrist folds back.
                float behind = Vector3.Dot(root.position - wrist, root.forward);
                wrist += root.forward * Mathf.Max(0f, behind - .075f);

                // Long strides can carry the shoulder beyond the planted wrist's reach.
                // Shift the torso before solving the legs so both feet keep their anchors.
                float armLength = Vector3.Distance(shoulder.position, elbow.position) +
                                  Vector3.Distance(elbow.position, palm.position);
                Vector3 toWrist = wrist - shoulder.position;
                float excess = Mathf.Clamp(toWrist.magnitude - .96f * armLength, 0f, .18f);
                pelvis.position += toWrist.normalized * (movement * excess * (1f - swing));
                PoseFoot(left, stride, LeftSide, movement, cycleDistance, brain);
                PoseFoot(right, Mathf.Repeat(stride + .50f, 1f), RightSide, movement, cycleDistance, brain);
                // Let the supporting thumb clear the knee on the same side.
                float room = Vector3.Dot(wrist - left.Lower.position, outward);
                wrist += outward * Mathf.Max(0f, .225f - room);
                ClearFreeHand(movement);

                // Roll off the long outer claw onto the inner pair during support.
                Vector3 forward = root.forward - Vector3.up * (.20f + .45f * swing) + outward * (.10f * swing);
                Quaternion rotation = PalmRotation(forward, Vector3.up);
                Vector3 across = rotation * (Quaternion.Inverse(palm.rotation) * (outer.position - index.position));
                float roll = Mathf.Sign(Vector3.Dot(across, root.right)) * 11f * (1f - swing);
                rotation = Quaternion.AngleAxis(roll, forward) * rotation;
                Solve(shoulder, elbow, palm, wrist, outward * .9f + Vector3.up * .52f - root.forward * .68f, movement);
                palm.rotation = Quaternion.Slerp(palm.rotation, rotation, movement);
                // Close the arch between the two load-bearing outer tips.
                float pressure = movement * (1f - swing) * (1f - reach);
                middle.rotation = Quaternion.AngleAxis(5f * pressure, root.right) * middle.rotation;
                ring.rotation = Quaternion.AngleAxis(6f * pressure, root.right) * ring.rotation;
                if (palmDown && movement > .55f) brain.OnHandPlanted(wrist - Vector3.up * wristClearance);
            }

            if (reach <= .01f) return;
            // The hand draws in before each bite. Let the ribcage follow a moment later.
            float t = brain.GrabProgress;
            float squeeze = Mathf.Max(Clench(t, brain.FirstSnapTime), Clench(t, brain.SecondSnapTime));
            float heave = Mathf.Sin(2f * Mathf.PI * t) * Mathf.Sin(Mathf.PI * t);
            float pressureRoll = reach * (slam ? -1f : 1f) * (6f * heave + squeeze * 4f);
            chest.rotation = Quaternion.AngleAxis(pressureRoll, root.forward) *
                             Quaternion.AngleAxis(-5f * reach * squeeze, root.right) * chest.rotation;
            // The victim sways across the centre line. Keep the elbow outside
            // the ribs and let the fingers close inwards from the left flank.
            float sway = Vector3.Dot(grabTarget - root.position, outward);
            float lateral = .51f + .21f * sway + .045f * heave - .045f * squeeze;
            Vector3 target = grabTarget + outward * (lateral - sway) -
                root.forward * (.19f + .09f * squeeze) + Vector3.up * (-.03f + (slam ? -.07f : .055f) * squeeze);
            Quaternion grip = PalmRotation(root.forward + Vector3.down * (slam ? .46f : .03f),
                outward + Vector3.up * (.48f + .27f * heave));
            Solve(shoulder, elbow, palm, target, outward + Vector3.down * .31f, reach);
            // Share pronation with the forearm instead of twisting the entire
            // grip at a single wrist joint. Rotation about this axis fixes both ends.
            Quaternion hand = Quaternion.Slerp(palm.rotation, grip, reach);
            elbow.rotation = Quaternion.AngleAxis(64f * reach, palm.position - elbow.position) * elbow.rotation;
            palm.rotation = hand;
            Quaternion curl = Quaternion.AngleAxis(reach * (5f + 13f * squeeze), root.up);
            middle.rotation = curl * middle.rotation;
            ring.rotation = curl * ring.rotation;
            outer.rotation = curl * outer.rotation;
        }

        private static float Clench(float t, float bite) =>
            Ease(bite - .14f, bite - .025f, t) * (1f - Ease(bite - .025f, bite + .085f, t));

        private void ClearFreeHand(float weight)
        {
            if (freeShoulder == null || freeHand == null) return;
            // Preserve the animated elbow and finger curl. Abduct the whole arm
            // only as far as needed to pass the outside of the raised knee.
            float gap = Vector3.Dot(freeHand.position - right.Lower.position, root.right);
            if (gap >= .245f) return;
            Vector3 arm = freeHand.position - freeShoulder.position;
            Quaternion adjust = Quaternion.FromToRotation(arm, arm + root.right * (.245f - gap));
            freeShoulder.rotation = Quaternion.Slerp(Quaternion.identity, adjust, weight) * freeShoulder.rotation;
        }

        private void PoseFoot(Limb leg, float phase, float side, float movement, float distance, StalkerController brain)
        {
            Vector3 target = Step(leg.Contact, phase, .61f, side * .24f, -.06f, distance, .043f, .23f,
                out bool planted);
            Quaternion rotation = leg.End.rotation;
            Vector3 ankle = target + leg.End.position - leg.Toe.position;
            Solve(leg.Upper, leg.Lower, leg.End, ankle, root.forward + root.right * (side * .23f), movement);
            leg.End.rotation = rotation;
            if (planted && movement > .55f) brain.OnFootPlanted(target);
        }

        private Vector3 Step(Contact state, float phase, float stance, float side, float bias,
            float distance, float clearance, float lift, out bool newPlant)
        {
            Vector3 lead = Floor(root.position + root.right * side + root.forward * (bias + distance * stance * .46f), clearance);
            bool planted = phase < stance;
            newPlant = planted && !state.Planted;
            if (newPlant || !state.HasAnchor)
            {
                // At the contact boundary the root has already travelled the fraction of
                // the step sampled in this frame. Account for it even at low frame rates.
                state.Anchor = planted ? lead - root.forward * (phase * distance) : lead;
                state.HasAnchor = true;
            }
            state.Planted = planted;
            // On a pivot the body can rotate past a world-space anchor. Slide
            // just enough to keep it on its own side instead of crossing over.
            Vector3 outside = root.right * Mathf.Sign(side);
            float clearanceSide = Mathf.Abs(side) - .105f;
            float inside = clearanceSide - Vector3.Dot(state.Anchor - root.position, outside);
            if (inside > 0f) state.Anchor += outside * inside;
            if (planted) return state.Anchor;

            float t = Mathf.InverseLerp(stance, 1f, phase);
            Vector3 next = lead + root.forward * (distance * (1f - phase));
            next = Floor(next, clearance);
            return Vector3.Lerp(state.Anchor, next, Ease(0f, 1f, t)) +
                Vector3.up * (lift * Mathf.Sin(Mathf.PI * t) * Mathf.Sin(Mathf.PI * t));
        }

        private Vector3 Floor(Vector3 desired, float clearance)
        {
            Vector3 origin = desired + Vector3.up * .75f;
            int count = Physics.RaycastNonAlloc(origin, Vector3.down, groundHits, 1.45f,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float nearest = float.PositiveInfinity;
            float height = root.position.y;
            for (int i = 0; i < count; i++)
            {
                var hit = groundHits[i];
                if (hit.distance >= nearest || hit.normal.y < .57f || hit.transform.IsChildOf(root)) continue;
                nearest = hit.distance;
                height = hit.point.y;
            }
            desired.y = height + clearance;
            return desired;
        }

        private Quaternion PalmRotation(Vector3 fingerDirection, Vector3 dorsal)
        {
            Vector3 along = middle.position - palm.position;
            Vector3 palmNormal = Vector3.Cross(outer.position - index.position, along);
            if (Vector3.Dot(palmNormal, palm.rotation * MiddleSide) < 0f) palmNormal = -palmNormal;
            return Quaternion.LookRotation(fingerDirection, dorsal) *
                Quaternion.Inverse(Quaternion.LookRotation(along, palmNormal)) * palm.rotation;
        }

        // The dorsal side of the left hand lies toward the thumb-index
        // cross product. The imported wrist rolls with the surface.
        private static readonly Vector3 MiddleSide = Vector3.forward;

        private static void Solve(Transform upper, Transform lower, Transform end,
            Vector3 target, Vector3 pole, float weight)
        {
            Vector3 origin = upper.position;
            Vector3 a = lower.position - origin;
            Vector3 b = end.position - lower.position;
            Vector3 delta = target - origin;
            if (delta.sqrMagnitude < .0001f) return;
            Vector3 axis = delta.normalized;
            float l1 = a.magnitude;
            float l2 = b.magnitude;
            float reach = Mathf.Clamp(delta.magnitude, Mathf.Abs(l1 - l2) + .015f, (l1 + l2) * .985f);
            float projection = (l1 * l1 - l2 * l2 + reach * reach) / (2f * reach);
            float height = Mathf.Sqrt(Mathf.Max(0f, l1 * l1 - projection * projection));
            Vector3 bend = Vector3.ProjectOnPlane(pole, axis).normalized;
            Vector3 joint = origin + axis * projection + bend * height;
            Quaternion proximal = Quaternion.FromToRotation(a, joint - origin) * upper.rotation;
            upper.rotation = Quaternion.Slerp(upper.rotation, proximal, weight);
            Vector3 wanted = origin + axis * reach - lower.position;
            Quaternion distal = Quaternion.FromToRotation(end.position - lower.position, wanted) * lower.rotation;
            lower.rotation = Quaternion.Slerp(lower.rotation, distal, weight);
        }

        private static float Ease(float a, float b, float t) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, t));
    }
}
