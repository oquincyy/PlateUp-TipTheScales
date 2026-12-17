using System;
using System.Collections.Generic;
using Kitchen;
using Unity.Collections;
using Unity.Entities;

namespace TipTheScales
{
    internal static class CoursePayments
    {
        internal static void ReadPendingCharges(
            EntityManager manager, EntityQuery pendingCharges, Dictionary<Entity, long> totals)
        {
            totals.Clear();
            using var entities = pendingCharges.ToEntityArray(Allocator.Temp);
            foreach (Entity entity in entities)
            {
                Entity group = manager.GetComponentData<CEventDependsOnGroup>(entity).Group;
                int amount = manager.GetComponentData<CMoneyTrackEvent>(entity).Amount;
                totals.TryGetValue(group, out long total);
                totals[group] = total + amount;
            }
        }

        internal static int CompletedBill(Entity group, int reward,
            Dictionary<Entity, long> before, Dictionary<Entity, long> after)
        {
            // The game records final price modifiers and clears CGroupReward when it pays.
            before.TryGetValue(group, out long pendingBefore);
            after.TryGetValue(group, out long pendingAfter);
            return (int)Math.Max(0L, Math.Min(int.MaxValue, reward + pendingAfter - pendingBefore));
        }
    }
}
