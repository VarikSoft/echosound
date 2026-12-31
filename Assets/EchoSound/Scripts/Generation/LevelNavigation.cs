using System;
using System.Collections.Generic;
using EchoSound.Rooms;
using UnityEngine;
using UnityEngine.AI;

namespace EchoSound.Generation
{
    /// <summary>Builds and owns walkable surfaces from the rooms that are actually present.</summary>
    public sealed class LevelNavigation : IDisposable
    {
        private NavMeshData data;
        private NavMeshDataInstance instance;

        public void Bake(IEnumerable<RoomTemplate> rooms, float radius)
        {
            Dispose();
            var sources = new List<NavMeshBuildSource>();
            var roomSources = new List<NavMeshBuildSource>();
            var markup = new List<NavMeshBuildMarkup>();
            Bounds bounds = default;
            bool hasRooms = false;
            foreach (RoomTemplate room in rooms)
            {
                if (room == null || !room.gameObject.activeInHierarchy) continue;
                roomSources.Clear();
                NavMeshBuilder.CollectSources(room.transform, Physics.DefaultRaycastLayers,
                    NavMeshCollectGeometry.PhysicsColliders, 0, markup, roomSources);
                foreach (var source in roomSources)
                {
                    if (source.component is not Collider collider || collider.isTrigger ||
                        collider.attachedRigidbody != null || collider.GetComponentInParent<NavMeshObstacle>() != null)
                        continue;
                    sources.Add(source);
                }

                var area = room.WorldArea;
                var roomBounds = new Bounds(new Vector3(area.center.x, room.transform.position.y, area.center.z),
                    new Vector3(area.size.x + 1f, 26f, area.size.z + 1f));
                if (hasRooms) bounds.Encapsulate(roomBounds);
                else bounds = roomBounds;
                hasRooms = true;
            }

            if (sources.Count == 0) return;
            var settings = NavMesh.GetSettingsByID(0);
            settings.agentRadius = radius;
            settings.agentClimb = Mathf.Min(settings.agentClimb, .38f);
            data = NavMeshBuilder.BuildNavMeshData(settings, sources, bounds, Vector3.zero, Quaternion.identity);
            if (data != null) instance = NavMesh.AddNavMeshData(data);
        }

        public void Dispose()
        {
            if (instance.valid) instance.Remove();
            if (data == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(data);
            else UnityEngine.Object.DestroyImmediate(data);
            data = null;
        }
    }
}
