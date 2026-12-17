using System;
using System.Collections.Generic;
using Kitchen;
using KitchenMods;
using Unity.Collections;
using Unity.Entities;

namespace TipTheScales
{
    [UpdateInGroup(typeof(UpdateCustomerStatesGroup), OrderFirst = true)]
    public sealed class SampleService : DaySystem, IModSystem
    {
        internal readonly struct Group
        {
            internal readonly Entity CustomerGroup;
            internal readonly Entity Table;
            internal readonly bool Queued;
            internal readonly bool AwaitingOrder;
            internal readonly float? Patience;
            internal readonly int CustomerCount;
            internal readonly int CourseReward;

            internal Group(Entity customerGroup, Entity table, bool queued, bool awaitingOrder, float? patience,
                int customerCount, int courseReward)
            {
                CustomerGroup = customerGroup;
                Table = table;
                Queued = queued;
                AwaitingOrder = awaitingOrder;
                Patience = patience;
                CustomerCount = customerCount;
                CourseReward = courseReward;
            }
        }

        internal readonly List<Group> Groups = new List<Group>();
        internal readonly Dictionary<Entity, long> PendingCharges = new Dictionary<Entity, long>();
        internal float? QueuePatience { get; private set; }
        private EntityQuery customers;
        private EntityQuery queue;
        private EntityQuery pendingCharges;

        protected override void Initialise()
        {
            base.Initialise();
            RequireSingletonForUpdate<SMoney>();
            customers = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<CCustomerGroup>(), ComponentType.ReadOnly<CPatience>(), ComponentType.ReadOnly<CGroupMember>() },
                Any = new[] { ComponentType.ReadOnly<CGroupQueue>(), ComponentType.ReadOnly<CAssignedTable>() },
                None = new[] { ComponentType.ReadOnly<CGroupLeaving>() }
            });
            queue = GetEntityQuery(ComponentType.ReadOnly<SQueueMarker>(), ComponentType.ReadOnly<CPatience>());
            pendingCharges = GetEntityQuery(ComponentType.ReadOnly<CEventDependsOnGroup>(), ComponentType.ReadOnly<CMoneyTrackEvent>());
        }

        protected override void OnUpdate()
        {
            Groups.Clear();
            PendingCharges.Clear();
            QueuePatience = null;
            if (Has<SPracticeMode>() || Has<SGameOver>() || customers.IsEmpty)
                return;

            if (queue.CalculateEntityCount() == 1)
            {
                // The queue timer only runs while someone waits at the door. Until then it is idle (and at the
                // start of a run it is not even initialised), which means nobody has waited: full patience.
                var queuePatience = queue.GetSingleton<CPatience>();
                QueuePatience = queuePatience.Active ? RemainingShare(queuePatience) : 1f;
            }

            var members = GetBufferFromEntity<CGroupMember>(isReadOnly: true);
            CompleteDependency();
            bool awaitingAnyCourse = false;
            using var entities = customers.ToEntityArray(Allocator.Temp);
            foreach (Entity entity in entities)
            {
                bool queued = EntityManager.HasComponent<CGroupQueue>(entity);
                Entity table = DiningTable(EntityManager, entity);
                bool awaiting = EntityManager.HasComponent<CGroupAwaitingOrder>(entity);
                float? patience = RemainingShare(EntityManager.GetComponentData<CPatience>(entity));
                int courseReward = awaiting ? GetOrDefault<CGroupReward>(entity).Amount : 0;
                Groups.Add(new Group(entity, table, queued, awaiting, patience, members[entity].Length, courseReward));
                awaitingAnyCourse |= awaiting;
            }

            if (awaitingAnyCourse)
                CoursePayments.ReadPendingCharges(EntityManager, pendingCharges, PendingCharges);
        }

        protected override void OnStopRunning()
        {
            Groups.Clear();
            PendingCharges.Clear();
            QueuePatience = null;
            base.OnStopRunning();
        }

        internal static Entity DiningTable(EntityManager manager, Entity group)
        {
            // The queue marker stays on groups at waiting tables and host stands.
            if (manager.HasComponent<CGroupQueue>(group) || !manager.HasComponent<CAssignedTable>(group))
                return Entity.Null;

            return manager.GetComponentData<CAssignedTable>(group).Table;
        }

        /// <summary>
        /// Patience left as PlateUp's own bar reads it (CustomerIndicatorView): RemainingTime is already a
        /// fraction of the phase. Patience Percent shows the same value.
        /// </summary>
        internal static float? RemainingShare(CPatience patience)
        {
            if (!patience.Active || patience.StartTime <= 0f || float.IsNaN(patience.RemainingTime))
                return null;

            return Math.Max(0f, Math.Min(1f, patience.RemainingTime));
        }
    }
}
