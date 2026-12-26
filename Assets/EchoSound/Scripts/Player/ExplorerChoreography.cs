using UnityEngine;
using static UnityEngine.Mathf;

namespace EchoSound
{
    // Procedural layer over the current Animator/PlayableGraph pose. All targets are
    // in the diver's space, in metres. Only the visual skeleton moves.
    internal static class ExplorerChoreography
    {
        private static float Ease(float a, float b, float t) => SmoothStep(0, 1, InverseLerp(a,b,t));
        private static float Positive(float value) => Max(0,value);

        internal static float Tempo(ExplorerEmote move) => move switch
        {
            ExplorerEmote.SixSeven => 98,
            ExplorerEmote.DefaultStep => 112,
            ExplorerEmote.TocToc => 128,
            ExplorerEmote.Floss => 82,
            _ => 116
        };

        internal static void Apply(Transform root, Transform[] bones, ExplorerEmote move, float t,
            float weight, bool first, float tuck, float footwork, float pitch, float drop)
        {
            float beat = t*Tempo(move)/60;
            float phase = beat*PI, rock = Sin(phase), bounce = Cos(phase*2);
            float swing = Sin(phase*2);
            float inhale = Ease(0,.43f,t) * (1-Ease(.49f,1.33f,t));
            float sigh = Ease(.42f,1.15f,t) * (1-Ease(1.27f,2.1f,t));
            float wipe = Ease(.08f,.50f,t) * (1-Ease(1.04f,1.63f,t));
            // Eight-count shuffle. The joins are on the rocking step, away from the clap and finish.
            float count = Repeat(beat, 8);
            float clap = Ease(1.9f, 2.4f, count) * (1 - Ease(2.53f, 3.03f, count));
            float reach = Ease(3.12f, 3.85f, count) * (1 - Ease(4.22f, 4.9f, count));
            float fold = Ease(5.58f, 6.27f, count) * (1 - Ease(7.43f, 8, count));
            // Accent every third knee lift, switching sides each time.
            float kick = Ease(.55f, .94f, -Cos(phase * (2f/3f)));
            float pass = Sin(phase * (2f/3f));
            float balance = Sin(phase*2 + .23f*Sin(phase*4));
            float lean = 0, roll = 0, turn = 0, sway = 0, dip = 0, nod = 0;
            switch (move)
            {
                case ExplorerEmote.SixSeven:
                    sway = .045f*rock;
                    dip = .035f + .018f*Cos(phase*4);
                    roll = 6*balance;
                    turn = 10*rock;
                    lean = -4;
                    nod = 6*Cos(phase*2-.55f);
                    break;
                case ExplorerEmote.DefaultStep:
                    sway = -.086f*rock*(1-fold) + .048f*fold;
                    dip = (.063f + .043f*bounce)*(1 - .8f*fold) + .045f*clap;
                    lean = 7*swing + 10*clap - 9*reach - 5*fold;
                    turn = 16*rock*(1-fold) - 25*reach + 15*fold;
                    roll = -9*rock*(1-fold) + 10*reach;
                    nod = 8*bounce + 8*fold*Sin(phase*4);
                    break;
                case ExplorerEmote.TocToc:
                    sway = -.108f*rock;
                    dip = .055f + .047f*bounce;
                    lean = -8 - 7*kick + 4*bounce;
                    roll = -7*rock;
                    turn = -14*rock;
                    nod = 10 + 7*Cos(phase*2 - .32f);
                    break;
                case ExplorerEmote.Floss:
                    // Counter-swing the hips. Every third swing wraps the other arm behind the pack.
                    sway = -.122f*Sin(phase*2 - .16f);
                    dip = .04f + .022f*swing*swing;
                    roll = -13*swing;
                    turn = 19*pass;
                    nod = 4*bounce;
                    break;
                case ExplorerEmote.Flinch:
                    lean = -12; turn = -14; roll = 7; nod = 16;
                    break;
                case ExplorerEmote.Phew:
                    lean = -7*inhale + 14*sigh;
                    roll = -5*wipe;
                    turn = -9*wipe + 6*sigh;
                    nod = -8*inhale + 12*sigh;
                    break;
                case ExplorerEmote.Wave:
                    roll = 8; turn = 10; nod = 5*Sin(7*t);
                    break;
            }

            var hips = bones[0];
            float legWeight = weight * footwork;
            bool placeFeet = legWeight > 0 && ExplorerEmotes.IsDance(move);
            Vector3 leftAnkle = placeFeet ? root.InverseTransformPoint(bones[12].position) : default;
            Vector3 rightAnkle = placeFeet ? root.InverseTransformPoint(bones[15].position) : default;
            float floor = hips.localPosition.z + .216f*tuck;
            float body = first ? .46f : 1;
            hips.localPosition += new Vector3(sway*body,-dip,0)*legWeight;
            hips.localRotation *= Quaternion.Euler(0,-turn*.34f*legWeight*body,0);
            bones[1].localRotation *= Quaternion.Euler(new Vector3(lean,turn*.7f,roll)*(weight*body));
            bones[2].localRotation *= Quaternion.Euler(new Vector3(0,turn*.64f,-roll*.28f)*(weight*body));
            bones[3].localRotation *= Quaternion.Euler(new Vector3(nod,-turn*.75f,-roll*.5f)*weight);

            Vector3 shoulders = root.InverseTransformPoint((bones[4].position+bones[7].position)*.5f);
            // The owner's gestures are framed below the gaze. Follow modest head turns,
            // then let the player look past the hands to the boots or the ceiling.
            float tilt = (pitch < 0 ? 32 : 57) * Sin(pitch * Deg2Rad);
            if (pitch < 0 && move == ExplorerEmote.DefaultStep) tilt *= 1 - fold;
            var gaze = first ? Quaternion.Euler(tilt, 0, 0) : Quaternion.identity;
            var eye = new Vector3(0, 1.6f - drop, 0);
            for (int s=-1; s<=1; s+=2)
            {
                int arm = s<0 ? 4 : 7, leg = s<0 ? 10 : 13;
                float step = Positive(s*rock);
                float forward = 0, lift = 0, toe = 0, spread = .154f;
                // Observer targets are relative to the shoulders. The owner uses
                // the same beat, with hand positions relative to the eyes.
                Vector3 wrist = new(s*.32f,-.5f,.14f);
                Vector3 near = new(s*.265f, -.265f, .384f);
                float curl = 7;
                switch (move)
                {
                    case ExplorerEmote.SixSeven:
                        // Keep the elbows tucked and trade height between the two open palms.
                        wrist = new Vector3(s*.372f, -.084f+s*.16f*balance, .373f+s*.026f*bounce);
                        near = new Vector3(s*(.229f + .017f*bounce), -.178f + s*.089f*balance,
                            .393f + s*.026f*Cos(phase*2 - .3f));
                        break;
                    case ExplorerEmote.DefaultStep:
                        // Shuffle on the heels, meet palms, throw one arm out, then settle arms folded.
                        float skip = step*(1-fold)*(1-clap);
                        spread = .158f + .047f*skip + .037f*fold - .055f*clap;
                        forward = .246f*skip + s*.064f*fold;
                        lift = .115f*skip;
                        toe = -23*skip;
                        float pump = Cos(phase*2 - .5f);
                        wrist = new Vector3(s*(.408f+.118f*pump), -.248f+.18f*pump-.08f*s*rock, .16f+.215f*swing);
                        near = new Vector3(s*(.243f + .078f*pump) + .032f*rock,
                            -.19f + .061f*pump - .053f*s*rock, .394f + .034f*swing);
                        wrist = Vector3.Lerp(wrist, new Vector3(s*.05f,-.076f,.425f), clap);
                        near = Vector3.Lerp(near, new Vector3(s*.073f, -.144f, .371f), clap);
                        wrist = Vector3.Lerp(wrist, s > 0 ? new Vector3(.573f,.167f,.325f)
                            : new Vector3(-.133f,-.144f,.294f), reach);
                        near = Vector3.Lerp(near, s > 0 ? new Vector3(.285f, -.049f, .414f)
                            : new Vector3(-.172f, -.213f, .38f), reach);
                        wrist = Vector3.Lerp(wrist, new Vector3(-s*.103f,-.137f+s*.077f,.308f+s*.028f), fold);
                        near = Vector3.Lerp(near, new Vector3(s*.074f, -.154f-s*.026f, .341f-s*.081f), fold);
                        // Overlap the gloves in depth and leave room for the wrist display.
                        near.y += s*.034f*Sin(fold*PI);
                        break;
                    case ExplorerEmote.TocToc:
                        // A springy supporting leg and a second accent on the outstretched hands.
                        float knee = Ease(.02f,.91f,step);
                        float snap = Ease(.5f,.96f,step)*kick;
                        float knock = Cos(phase*4 - .54f);
                        forward = .277f*knee + .255f*snap;
                        lift = .3f*knee + .072f*snap;
                        toe = 22*knee - 34*snap;
                        spread = .139f + .061f*knee;
                        wrist = new Vector3(s*(.676f+.065f*knock), .025f+.104f*s*rock-.088f*bounce, .183f+.068f*swing);
                        near = new Vector3(s*(.368f+.019f*knock), -.146f+.073f*s*rock-.029f*bounce,
                            .388f + .018f*swing);
                        curl = -11;
                        break;
                    case ExplorerEmote.Floss:
                        spread = .193f;
                        float behind = Ease(.28f,.79f,s*pass);
                        float outside = Positive(s*swing);
                        float arc = swing*swing;
                        float depth = Lerp(.326f-.172f*outside, -.403f+.143f*outside, behind);
                        wrist = new Vector3(s*.308f+.407f*swing, -.503f+.172f*arc, depth);
                        // Send the back hand down past the outside seam while the other sweeps across.
                        float sweep = Sin(phase*2 - .14f);
                        near = Vector3.Lerp(new Vector3(s*.185f + .261f*sweep, -.196f + .061f*arc, .414f),
                            new Vector3(s*(.33f+.07f*outside), -.371f, .274f), Ease(.34f,.93f,s*pass));
                        curl = 0;
                        break;
                    case ExplorerEmote.Flinch:
                        wrist = new Vector3(s*.225f,.08f+s*.055f,.31f);
                        near = new Vector3(s*.19f, -.1f+s*.032f, .349f);
                        break;
                    case ExplorerEmote.Phew:
                        if (s > 0)
                        {
                            float across = Ease(.46f,1.13f,t);
                            wrist = Vector3.Lerp(wrist,new Vector3(-.052f+.39f*across,.219f-.046f*across,.31f),wipe);
                            near = Vector3.Lerp(near,new Vector3(.074f+.23f*across, .053f-.063f*across, .328f),wipe);
                            curl = 32*wipe;
                        }
                        else
                        {
                            wrist = new Vector3(-.16f,-.134f+.082f*inhale,.293f);
                            near = new Vector3(-.217f, -.253f+.062f*inhale-.065f*sigh, .37f);
                        }
                        break;
                    case ExplorerEmote.Wave:
                        if (s>0)
                        {
                            float wave = Sin(t*12);
                            wrist = new Vector3(.412f+.142f*wave,.246f-.038f*wave*wave,.237f);
                            near = new Vector3(.241f+.079f*wave, -.081f-.019f*wave*wave, .338f+.017f*Cos(t*12));
                            curl = -5;
                        }
                        break;
                }
                if (placeFeet)
                {
                    // Pivot about the toe or heel, including the length of the boot sole.
                    float radians = toe*Deg2Rad;
                    float ankle = .105f*Cos(radians) + (toe>0 ? .246f : .105f)*Abs(Sin(radians));
                    Vector3 foot = new(s*spread,ankle+lift,floor+forward);
                    // Blend foot positions before solving so the hip dip cannot sink a boot into the floor.
                    foot = Vector3.Lerp(s < 0 ? leftAnkle : rightAnkle, foot, legWeight);
                    var boot = bones[leg+2];
                    var bootRotation = Quaternion.Slerp(boot.rotation,root.rotation*Quaternion.Euler(toe,s*9,0),legWeight);
                    Solve(root,bones,leg,foot,new Vector3(s*.15f,0,1),legWeight,false);
                    boot.rotation = bootRotation;
                }
                if (first)
                {
                    if (move == ExplorerEmote.Wave && s < 0) continue;
                    near.x += .4f*shoulders.x;
                    near.y += .18f*(shoulders.y + drop - 1.395f);
                    PoseGlove(root, bones, arm, s, move, eye + gaze*near, gaze, weight, clap, fold, wipe, phase, t);
                    continue;
                }
                Vector3 target = shoulders+wrist;
                var hand = bones[arm+2];
                var relaxed = hand.rotation;
                // A down-and-out pole lines up with the arm on a backswing and flips
                // the elbow. Keep the bending plane behind the shoulder on those moves.
                var elbow = move switch
                {
                    ExplorerEmote.SixSeven => new Vector3(-s*.1f,-1,-.28f),
                    ExplorerEmote.Floss => new Vector3(s*.44f,-.2f,-1),
                    ExplorerEmote.DefaultStep => new Vector3(s*.55f,-.86f,-1.23f),
                    _ => new Vector3(s*.92f,-1,-.64f)
                };
                Solve(root,bones,arm,target,elbow,weight,true);
                if (move == ExplorerEmote.SixSeven)
                {
                    bones[arm+1].localRotation *= Quaternion.Euler(0,s*58*weight,0);
                    var palm = Quaternion.Euler(-99-s*9*balance,s*11,0) * Quaternion.Euler(0,s*90,0);
                    hand.rotation = Quaternion.Slerp(relaxed, root.rotation * palm, weight);
                }
                else if (move == ExplorerEmote.DefaultStep && clap > 0)
                {
                    var meeting = root.rotation * Quaternion.Euler(-118,0,0);
                    var basePose = hand.parent.rotation * Quaternion.Euler(curl,-s*18,0);
                    hand.rotation = Quaternion.Slerp(relaxed, Quaternion.Slerp(basePose, meeting, clap), weight);
                }
                else if (move == ExplorerEmote.Wave && s > 0)
                {
                    var palm = Quaternion.AngleAxis(-28*Sin(t*12), Vector3.forward) * Quaternion.Euler(0,-90,180);
                    hand.rotation = Quaternion.Slerp(relaxed, root.rotation * palm, weight);
                }
                else hand.localRotation = Quaternion.Slerp(hand.localRotation, Quaternion.Euler(curl,-s*18,0),weight);
            }
        }

        // The arm is still two rigid links. A soft reach limit keeps a little bend at
        // full extension so the cuffs don't snap as a moving shoulder passes the target.
        private static void PoseGlove(Transform root, Transform[] bones, int arm, int side, ExplorerEmote move,
            Vector3 target, Quaternion gaze, float weight, float clap, float fold, float wipe, float phase, float t)
        {
            var upper = bones[arm];
            var forearm = bones[arm+1];
            var glove = bones[arm+2];
            Vector3 shoulder = root.InverseTransformPoint(upper.position);
            Vector3 delta = target - shoulder;
            float length = forearm.localPosition.magnitude + glove.localPosition.magnitude;
            const float soften = .056f;
            float excess = delta.magnitude - (length - soften);
            if (excess > 0)
                target = shoulder + delta.normalized * (length - soften * Exp(-excess / soften));

            // Keep the elbows out of the sight line. Rotate the forearm with the
            // palm so the fingers don't swivel independently of the cuff.
            float spread = .66f, twist = -9, curl = 7;
            bool wave = move == ExplorerEmote.Wave;
            switch (move)
            {
                case ExplorerEmote.SixSeven:
                    spread = .2f;
                    twist = 32;
                    break;
                case ExplorerEmote.DefaultStep:
                    spread = .69f - .26f*fold;
                    twist = -18 + 48*clap;
                    break;
                case ExplorerEmote.TocToc:
                    spread = .26f;
                    float accent = Sin(phase - .22f);
                    twist = -45 - side*16*accent;
                    curl = 7 - side*11*accent;
                    break;
                case ExplorerEmote.Floss:
                    spread = .54f;
                    float sweep = Sin(phase*2 - .36f);
                    twist = -24 + side*17*sweep;
                    curl = 11 + side*9*sweep;
                    break;
                case ExplorerEmote.Phew:
                    if (side > 0) twist = 5*wipe;
                    break;
                case ExplorerEmote.Flinch:
                    spread = .46f;
                    twist = -48;
                    curl = -21;
                    break;
                case ExplorerEmote.Wave:
                    spread = .26f;
                    twist = -66;
                    break;
            }

            var pole = gaze * new Vector3(side * spread, -1, 0);
            Solve(root, bones, arm, target, pole, weight, true);
            forearm.localRotation *= Quaternion.Euler(0, side*twist*weight, 0);
            Quaternion frame = root.rotation * gaze;
            Quaternion aim = forearm.rotation * Quaternion.Euler(curl, 0, 0);
            if (move == ExplorerEmote.SixSeven)
            {
                float lag = Sin(phase*2 - .54f);
                aim = frame * Quaternion.Euler(-109 - side*5*lag, side*8, 0) * Quaternion.Euler(0, side*90, 0);
            }
            else if (wave)
            {
                float fan = Sin(t*12 - .4f);
                aim = frame * Quaternion.AngleAxis(-24*fan, Vector3.forward) *
                    Quaternion.Euler(-173, 0, 0) * Quaternion.Euler(0, -86, 0);
            }
            else if (move == ExplorerEmote.DefaultStep && clap > 0)
                aim = Quaternion.Slerp(aim, frame * Quaternion.Euler(-128, -side*10, 0), clap);
            else if (move == ExplorerEmote.Phew && side > 0)
                aim = Quaternion.Slerp(aim, frame * Quaternion.Euler(-134, -52, 0) * Quaternion.Euler(0, 52, 0), wipe);
            else if (move == ExplorerEmote.DefaultStep && fold > 0)
                aim = Quaternion.Slerp(aim, frame * Quaternion.Euler(-121, -side*64, 0) * Quaternion.Euler(0, -side*55, 0), fold);

            // Pronation belongs to the forearm. Keep the palm aligned with the
            // cuff and cap wrist flexion, especially while looking at the floor.
            Quaternion aligned = Quaternion.FromToRotation(aim * Vector3.up, forearm.up) * aim;
            forearm.rotation = Quaternion.Slerp(forearm.rotation, aligned, weight);
            glove.rotation = Quaternion.Slerp(glove.rotation, Quaternion.RotateTowards(aligned, aim, 47), weight);
        }

        // Two-link inverse kinematics. The pole picks a side of the bending plane,
        // keeping knees forward and elbows away from the torso.
        private static void Solve(Transform root, Transform[] bones, int joint, Vector3 goal,
            Vector3 pole, float weight, bool arm)
        {
            Transform upper = bones[joint], lower = bones[joint+1];
            float a = lower.localPosition.magnitude, b = bones[joint+2].localPosition.magnitude;
            Vector3 reach = goal-root.InverseTransformPoint(upper.position);
            if (reach.sqrMagnitude < .000001f) return;
            float distance = Clamp(reach.magnitude,Abs(a-b)+.001f,a+b-.001f);
            Vector3 axis = reach.normalized;
            Vector3 bend = Vector3.ProjectOnPlane(pole,axis).normalized;
            if (bend.sqrMagnitude < .5f) return;
            float along = (a*a-b*b+distance*distance)/(2*distance);
            Vector3 first = axis*along+bend*Sqrt(Max(0,a*a-along*along));
            Vector3 second = axis*distance-first;
            Vector3 right = Vector3.Cross(arm ? -bend : bend,axis);
            Quaternion Aim(Quaternion from, Vector3 segment)
            {
                var to = root.rotation * Quaternion.LookRotation(Vector3.Cross(right,-segment),-segment);
                var blended = Quaternion.Slerp(from, to, weight);
                if (arm || weight >= 1) return blended;
                // Foot positions are already blended. Only ease the twist around each leg segment.
                return Quaternion.FromToRotation(blended * Vector3.down, to * Vector3.down) * blended;
            }
            Quaternion lowerRotation = lower.rotation;
            upper.rotation = Aim(upper.rotation,first);
            lower.rotation = Aim(lowerRotation,second);
        }
    }
}
