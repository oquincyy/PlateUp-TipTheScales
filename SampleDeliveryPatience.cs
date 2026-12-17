using System;
using System.Collections.Generic;
using Kitchen;
using KitchenMods;
using Unity.Collections;
using Unity.Entities;

namespace TipTheScales
{
    [UpdateInGroup(typeof(PostResolveSatisfactionsGroup), OrderFirst = true)]
    public sealed class SampleDeliveryPatience : DaySystem, IModSystem
    {
        private readonly Dictionary<Entity, float> deliveryPatience = new Dictionary<Entity, float>();
        private EntityQuery orders;
        private EntityQuery partialOrders;

        protected override void Initialise()
        {
            base.Initialise();
            RequireSingletonForUpdate<SMoney>();
            orders = GetEntityQuery(ComponentType.ReadOnly<COrderAcceptance>());
            partialOrders = GetEntityQuery(ComponentType.ReadOnly<CPartialOrderAcceptance>());
        }

        protected override void OnUpdate()
        {
            if (Has<SPracticeMode>() || Has<SGameOver>())
            {
                deliveryPatience.Clear();
                return;
            }

            if (orders.IsEmpty && partialOrders.IsEmpty)
                return;

            // The game's delivery handlers can refill or reset patience after accepting the plate.
            using var accepted = orders.ToComponentDataArray<COrderAcceptance>(Allocator.Temp);
            foreach (var order in accepted)
            {
                if (!order.IsExtraSatisfaction)
                    Remember(order.Group);
            }

            using var acceptedPartial = partialOrders.ToComponentDataArray<CPartialOrderAcceptance>(Allocator.Temp);
            foreach (var order in acceptedPartial)
                Remember(order.Group);
        }

        private void Remember(Entity group)
        {
            if (!EntityManager.HasComponent<CGroupAwaitingOrder>(group))
                return;

            // A party's plates can arrive one by one, and the first plate starts a fresh timer.
            // Keep the lowest reading so one late plate is not hidden by a later full timer.
            float? patience = SampleService.RemainingShare(GetOrDefault<CPatience>(group));
            if (!patience.HasValue)
                return;

            deliveryPatience[group] = deliveryPatience.TryGetValue(group, out float earlier)
                ? Math.Min(earlier, patience.Value)
                : patience.Value;
        }

        internal float? Take(Entity group)
        {
            if (!deliveryPatience.TryGetValue(group, out float patience))
                return null;

            deliveryPatience.Remove(group);
            return patience;
        }

        internal void Clear() => deliveryPatience.Clear();

        protected override void OnStopRunning()
        {
            Clear();
            base.OnStopRunning();
        }
    }
}
