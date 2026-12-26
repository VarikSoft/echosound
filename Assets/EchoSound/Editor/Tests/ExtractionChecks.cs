using System;
using System.Collections.Generic;
using EchoSound.Generation;
using EchoSound.Puzzles;
using EchoSound.Rooms;
using EchoSound.Testing;
using UnityEditor;
using UnityEngine;
using Phase = EchoSound.Testing.ExtractionRun.Phase;

namespace EchoSound.Editor.Tests
{
    public static class ExtractionChecks
    {
        [MenuItem("EchoSound/Checks/Validate extraction")]
        public static void Validate()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/EchoSound/Prefabs/Echo Core.prefab");
            Require(prefab && prefab.GetComponent<SalvageCore>() && prefab.GetComponent<Collider>().isTrigger &&
                prefab.GetComponent<MeshFilter>().sharedMesh, "Missing pickup or blocking collider.");
            var bin = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/EchoSound/Prefabs/Salvage Bin.prefab");
            Require(bin && bin.GetComponent<SalvageBin>() && !bin.GetComponent<Collider>().isTrigger &&
                bin.GetComponent<MeshFilter>().sharedMesh && bin.GetComponent<Renderer>().sharedMaterial, "Missing cargo bin.");
            var salvage = prefab.GetComponent<SalvageCore>().catalog;
            Require(salvage && salvage.items.Length >= 18, "Missing salvage catalog.");
            var meshes = new HashSet<Mesh>();
            var labels = new HashSet<string>();
            foreach (var item in salvage.items)
            {
                Require(item.mesh && meshes.Add(item.mesh) && Mathf.Abs(item.mesh.bounds.min.y) < .001f,
                    "Missing, repeated or floating mesh for " + item.label);
                Require(!string.IsNullOrWhiteSpace(item.label) && labels.Add(item.label) &&
                    item.kg is 2 or 5 or 8 && item.rooms.Length > 0, "Invalid salvage entry " + item.label);
            }
            CheckGrips(salvage);
            CheckPuzzleRewards(salvage);
            CheckDeepRecovery(salvage);
            CheckCrewOwnership(salvage);
            CheckTeamCargo(salvage);
            var sample = new ExtractionRun(RoomGraph.Chain(31), 42, 100, 75f, salvage);
            var ordinary = new HashSet<SalvageCatalog.Item>();
            for (int room = 1; room < 31; room++)
                if (sample.ValueAt(room) > 0) ordinary.Add(sample.ItemAt(room));
            Require(ordinary.Count == 12, "Repeated a find before using the full set.");
            for (int seed = -500; seed < 500; seed++)
            {
                var graph = new RoomGraph(seed, 2 + Math.Abs(seed) % 63, .35f);
                var run = new ExtractionRun(graph, seed, 100, 75f, salvage);
                var repeat = new ExtractionRun(graph, seed, 100, 75f, salvage);
                Require(!run.TryCollect(0), "Loot at the exit.");
                run.Advance(300f, true, true);
                Require(run.Status == Phase.Searching && run.Remaining == 75f, "Early escape or countdown.");
                int sum = 0;
                bool nearby = false;
                int[] distance = graph.Distances();
                for (int room = 1; room < graph.Nodes.Count; room++)
                {
                    int value = run.ValueAt(room);
                    Require(value == repeat.ValueAt(room) && run.ItemAt(room) == repeat.ItemAt(room),
                        "Placement or item changed on repeat.");
                    if (value == 0) continue;
                    Require(!run.ItemAt(room).puzzle && run.WeightOf(room) == run.ItemAt(room).kg, "Unexpected load.");
                    nearby |= distance[room] == 1;
                    Require(run.TryCollect(room) && run.Full && run.ValueAt(room) == 0 &&
                        run.Cargo == sum && run.Carried == value && !run.TryCollect(room), "Invalid pickup.");
                    Require(run.TryUnload() && !run.TryUnload() && !run.TryCollect(room) && run.LoadKg == 0,
                        "Delivery must be single-use.");
                    sum += value;
                }
                Require(nearby && run.Quota > 0 && (graph.Nodes.Count < 5 || run.Quota == 100), "Unfair quota.");
                Require(run.Status == Phase.Returning && run.Cargo == sum && run.Payout == 0, "Invalid cargo.");
                run.Advance(74f, true, false);
                run.Advance(0f, true, true);
                Require(run.Status == Phase.Returning && run.Remaining == 1f, "Pause changed outcome.");
                run.Advance(.5f, true, true);
                run.Advance(10f, false, false);
                Require(run.Status == Phase.Extracted && run.Payout == sum, "Lost a successful extraction.");
            }

            var timed = new ExtractionRun(RoomGraph.Chain(6), 7, 25, 30f, salvage);
            Require(timed.TryCollect(1) && !timed.TryCollect(2) && !timed.QuotaMet, "Extra slot without pack.");
            timed.Advance(25f, true, true);
            Require(timed.Status == Phase.Returning && timed.TryDrop(out int dropped) && dropped == 1 &&
                timed.ValueAt(1) == 25 && timed.LoadKg == 0 && !timed.TryDrop(out _), "Skipped bin or lost item.");
            Require(timed.TryCollect(1) && timed.TryUnload() && timed.QuotaMet && timed.TryCollect(2) &&
                timed.TryUnload() && timed.Remaining == 5f, "Extra loot reset the timer.");
            timed.Advance(5f, true, true);
            Require(timed.Status == Phase.TimedOut && timed.Payout == 0 && !timed.TryCollect(3), "Late escape.");
            var dead = new ExtractionRun(RoomGraph.Chain(2), 7, 100, 30f, salvage);
            dead.TryCollect(1);
            dead.TryUnload();
            dead.Advance(1f, false, true);
            Require(dead.Status == Phase.Killed && dead.Payout == 0, "Death must take priority.");
            UserInterfaceChecks.Validate();
            Debug.Log("[Extraction] 1000 layouts and extraction outcomes passed.");
        }

        private static void CheckTeamCargo(SalvageCatalog salvage)
        {
            var crew = new ExtractionRun(RoomGraph.Chain(4), 1, 100, 75f, salvage, crewSeat: 0);
            Require(crew.DesignateHeavyCargo(3) && crew.TryCrewGrip(0, 0) && !crew.TryCrewGrip(0, 1) &&
                !crew.TryCrewGrip(1, 0) && !crew.TryCrewUnload(0), "The two handles require two distinct free divers.");
            Require(crew.Status == Phase.Searching && crew.Carried == 0 && !crew.TryCrewCollect(2, 3),
                "A case on one handle contributes no credit and needs the second handle.");
            Require(crew.TryCrewGrip(1, 1) && crew.HeavyLifted && crew.Status == Phase.Searching &&
                crew.Carried == 85, "A lifted case counts once against the return threshold.");
            Require(crew.TryCrewDrop(1, out int dropped) && dropped == 3 && crew.CrewHand(0) < 0 &&
                crew.CrewHand(1) < 0 && crew.ValueAt(3) == 85, "Either diver can drop the case and free both hands.");
            Require(crew.TryCrewCollect(2, 1) && crew.TryCrewUnload(2) &&
                crew.TryCrewGrip(1, 0) && crew.TryCrewGrip(0, 1) &&
                crew.Status == Phase.Returning && crew.TryCrewUnload(1) && !crew.TryCrewUnload(0) &&
                crew.Cargo == 110 && crew.Count == 2, "Delivering a shared case counts once and clears both holds.");
        }

        private static void CheckCrewOwnership(SalvageCatalog salvage)
        {
            var crew = new ExtractionRun(RoomGraph.Chain(3), 1, 60, 120f, salvage, hasPack: true, crewSeat: 0);
            Require(crew.CrewMode && !crew.HasPack && crew.TryCrewCollect(0, 1) &&
                !crew.TryCrewCollect(1, 1) && !crew.TryCrewCollect(0, 2), "Each salvage item has one owner and each diver has one hand slot.");
            Require(crew.Status == Phase.Searching && crew.TryCrewCollect(1, 2) && crew.Status == Phase.Returning &&
                crew.Hand == 1 && crew.CrewHand(1) == 2 && crew.Cargo == 0,
                "Crew-wide collected cargo starts the shared countdown.");
            Require(crew.TryCrewDrop(1, out int dropped) && dropped == 2 && crew.ValueAt(2) == 35 &&
                crew.TryCrewCollect(1, dropped) && crew.TryCrewUnload(1) && !crew.TryCrewUnload(1) &&
                crew.Cargo == 35 && crew.Hand == 1 && !crew.QuotaMet, "A teammate cannot duplicate or unload another diver's cargo.");
            Require(crew.TryCrewUnload(0) && crew.QuotaMet && crew.Count == 2, "Deliveries from both seats count towards one quota.");
            crew.Advance(1f, true, false);
            Require(!crew.Finished, "The crew must reach the exit.");
            crew.Advance(1f, true, true);
            Require(crew.Status == Phase.Extracted, "The crew can extract after reaching the exit together.");
            crew.AssignCrewPayout(new[] { 0, 1 });
            Require(crew.LocalCrewPayout == 30, "A successful crew shares its bank payout.");

            var fullCrew = new ExtractionRun(RoomGraph.Chain(3), 1, 60, 120f, salvage, crewSeat: 5);
            Require(fullCrew.TryCrewCollect(4, 1) && fullCrew.TryCrewCollect(5, 2) &&
                fullCrew.Hand == 2 && fullCrew.CrewHand(4) == 1, "Fifth and sixth crew members have independent cargo slots.");
            Require(fullCrew.TryCrewUnload(4) && fullCrew.TryCrewUnload(5) && fullCrew.QuotaMet,
                "Both extra berths can contribute to the quota.");
            fullCrew.Advance(1f, true, true);
            fullCrew.AssignCrewPayout(new[] { 0, 1, 2, 3, 4, 5 });
            Require(fullCrew.LocalCrewPayout == 10, "The sixth diver receives an exact sixth of the training test payout.");
        }

        private static void CheckDeepRecovery(SalvageCatalog salvage)
        {
            for (int seed = -500; seed < 500; seed++)
            {
                var graph = new RoomGraph(seed, 32, .35f, true);
                var run = new ExtractionRun(graph, seed, 100, 75f, salvage, contractBonus: 75);
                var repeat = new ExtractionRun(graph, seed, 100, 75f, salvage, contractBonus: 75);
                int[] distance = graph.Distances();
                int farthest = 0;
                foreach (int doors in distance) farthest = Math.Max(farthest, doors);
                Require(run.ContractRoom > 0 && run.ContractRoom == repeat.ContractRoom &&
                    run.ValueAt(run.ContractRoom) > 0 && distance[run.ContractRoom] == farthest,
                    $"Deep recovery must place a repeatable, distant target (seed {seed}).");
            }

            var practice = new ExtractionRun(RoomGraph.Chain(2), 1, 25, 120f, salvage);
            Require(practice.ContractRoom == -1 && practice.ContractBonus == 0, "Training must have no bonus contract.");
            var accepted = new ExtractionRun(RoomGraph.Chain(5), 1, 100, 75f, salvage, contractBonus: 75);
            int target = accepted.ContractRoom;
            Require(accepted.TryCollect(target) && accepted.TryDrop(out int dropped) && dropped == target &&
                accepted.TryCollect(target) && accepted.TryUnload() && accepted.ContractDelivered &&
                accepted.Cargo == accepted.ValueOf(target) && !accepted.QuotaMet && accepted.Payout == 0,
                "A delivered target must count as ordinary cargo until extraction.");
            Require(accepted.TryCollect(3) && accepted.TryUnload() && accepted.QuotaMet, "Standard quota must still apply.");
            accepted.Advance(1f, true, true);
            Require(accepted.EarnedContractBonus == 75 && accepted.Payout == accepted.Cargo + 75,
                "Successful extraction must pay the bonus once.");

            var failed = new ExtractionRun(RoomGraph.Chain(2), 1, 25, 75f, salvage, contractBonus: 75);
            failed.TryCollect(failed.ContractRoom);
            failed.TryUnload();
            failed.Advance(75f, true, false);
            Require(failed.ContractDelivered && failed.EarnedContractBonus == 0 && failed.Payout == 0,
                "A failed extraction must forfeit the contract bonus.");
        }

        private static void CheckGrips(SalvageCatalog salvage)
        {
            const string root = "Assets/EchoSound/";
            var rig = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                root + "Prefabs/Player/Explorer.prefab"));
            try
            {
                var avatar = rig.GetComponent<ExplorerAvatar>();
                var bones = avatar.suitRenderer.bones;
                var walk = AssetDatabase.LoadAssetAtPath<AnimationClip>(root + "Art/Explorer/Animations/Walk.anim");
                var model = new GameObject("Grip check", typeof(MeshFilter), typeof(MeshRenderer));
                model.transform.SetParent(rig.transform, false);
                foreach (var item in salvage.items)
                {
                    var bounds = item.mesh.bounds;
                    Require(item.grip.x > 0 && bounds.size.magnitude < .8f, "Check dimensions of " + item.label);
                    model.GetComponent<MeshFilter>().sharedMesh = item.mesh;
                    avatar.Carry.Hold(model, null, item.kg, item.grip, item.roll);
                    Require(avatar.Carry.TwoHanded == (item.kg >= 5), "Wrong grip for " + item.label);
                    foreach (float pitch in new[] { -30, 0, 25, 45, 55, 80 })
                    foreach (float drop in new[] { 0, .55f })
                    {
                        walk.SampleAnimation(rig, drop > 0 ? .4f : .1f);
                        avatar.PoseBody(pitch, drop, true);
                        Require(model.transform.lossyScale == Vector3.one, "Resized " + item.label);
                        for (int side = avatar.Carry.TwoHanded ? -1 : 1; side <= 1; side += 2)
                        {
                            var contact = item.grip;
                            contact.x *= side;
                            var target = model.transform.TransformPoint(bounds.center +
                                Quaternion.AngleAxis(-item.roll, Vector3.forward) * contact);
                            var palm = bones[side > 0 ? 9 : 6].TransformPoint(-side * .045f, -.086f, 0);
                            Require(Vector3.Distance(target, palm) < .01f,
                                $"Detached glove on {item.label} at pitch {pitch}, drop {drop}.");
                        }
                    }
                    avatar.Carry.Clear();
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(rig); }
        }

        private static void CheckPuzzleRewards(SalvageCatalog salvage)
        {
            var catalog = AssetDatabase.LoadAssetAtPath<RoomCatalog>("Assets/EchoSound/Settings/DefaultRooms.asset");
            var rewards = new HashSet<SalvageCatalog.Item>();
            foreach (var entry in catalog.rooms)
            {
                var releases = Array.FindAll(entry.prefab.GetComponentsInChildren<Signal>(), s => s.ReleasesCore);
                bool puzzle = releases.Length > 0;
                var room = entry.prefab.GetComponent<RoomTemplate>();
                var name = room.displayName;
                var level = new ExtractionRun(RoomGraph.Chain(2), 7, 100, 30f, salvage, false,
                    puzzle ? new HashSet<int> { 1 } : null, new[] { null, room });
                var find = level.ItemAt(1);
                Require(puzzle == find.puzzle, "Incorrect reward tier in " + name);
                if (puzzle || Array.Exists(salvage.items, item => Array.IndexOf(item.rooms, name) >= 0))
                    Require(Array.IndexOf(find.rooms, name) >= 0, "Mismatched salvage in " + name);
                if (!puzzle) continue;
                Require(rewards.Add(find), "Repeated puzzle reward in " + name);
                Require(releases.Length == 1 && !releases[0].IsOn && entry.weight > 3, entry.prefab.name);
                var gate = entry.prefab.GetComponentInChildren<DoorLock>();
                var mover = entry.prefab.GetComponentInChildren<SignalMover>();
                if (gate) Require(gate.Input == releases[0], "Use final lock output in " + entry.prefab.name);
                if (mover) Require(mover.Input == releases[0], "Use final mover output in " + entry.prefab.name);
            }
            Require(rewards.Count >= 6, "Missing puzzle rewards.");
            var run = new ExtractionRun(RoomGraph.Chain(12), 42, 100, 75f, salvage, true, new HashSet<int> { 2, 11 });
            Require(run.ValueAt(11) > 55 && !run.TryCollect(11) && run.TryRelease(11) && !run.TryRelease(11),
                "A distant puzzle needs a guaranteed, locked reward.");
            Require(run.TryCollect(1) && !run.TryCollect(2) && run.TryRelease(2) && run.TryCollect(2) &&
                run.Hand == 2 && run.Back == 1 && run.Full && !run.TryCollect(3) &&
                run.LoadKg == run.WeightOf(1) + run.WeightOf(2), "Pack capacity or weight.");
            Require(run.TryDrop(out int id) && id == 2 && run.Hand == 1 && run.Back < 0 && run.TryCollect(2),
                "Dropped item could not be recovered.");
            Require(run.TryUnload() && run.Count == 2 && run.Cargo == 100 && run.QuotaMet && run.LoadKg == 0,
                "The bin must empty both slots.");
            Require(run.TryCollect(11), "Optional loot.");
            run.Advance(1f, true, true);
            Require(!run.Finished && run.TryUnload(), "The lift left before unloading.");
            run.Advance(1f, true, true);
            Require(run.Payout == 195 && !run.TryCollect(3) && !run.TryUnload(), "Incorrect payout.");
        }

        private static void Require(bool condition, string message)
        {
            if (!condition) throw new InvalidOperationException(message);
        }
    }
}
