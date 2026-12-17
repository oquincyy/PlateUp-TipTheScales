using System;
using System.Collections.Generic;
using Kitchen;
using KitchenData;
using KitchenMods;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace TipTheScales
{
    [UpdateAfter(typeof(UpdateCustomerStatesGroup))]
    [UpdateBefore(typeof(CommitCompletedGroups))]
    [UpdateBefore(typeof(MoneyTracker))]
    [UpdateBefore(typeof(EndOfDayProgressionGroup))]
    public sealed class SettleService : DaySystem, IModSystem
    {
        private sealed class Visit
        {
            internal bool TrackedFromSeating;
            internal long Bill;
            internal float? SeatingPatience;
            internal float? LowestHandoffPatience;

            internal void AddCourse(int bill, float? handoffPatience)
            {
                Bill += bill;
                if (handoffPatience.HasValue)
                    LowestHandoffPatience = Math.Min(LowestHandoffPatience ?? 1f, handoffPatience.Value);
            }
        }

        private readonly Dictionary<Entity, Visit> visits = new Dictionary<Entity, Visit>();
        private readonly HashSet<Entity> completedCourses = new HashSet<Entity>();
        private readonly Dictionary<Entity, long> finalCharges = new Dictionary<Entity, long>();
        private EntityQuery moneyQuery;
        private EntityQuery dayQuery;
        private EntityQuery courseCompletions;
        private EntityQuery pendingCharges;
        private EntityArchetype popupArchetype;
        private int currentDay;
        private ServiceLedger ledger;

        protected override void Initialise()
        {
            base.Initialise();
            moneyQuery = GetEntityQuery(ComponentType.ReadWrite<SMoney>());
            dayQuery = GetEntityQuery(ComponentType.ReadOnly<SDay>());
            courseCompletions = GetEntityQuery(ComponentType.ReadOnly<CGroupCompleteEvent>());
            pendingCharges = GetEntityQuery(ComponentType.ReadOnly<CEventDependsOnGroup>(), ComponentType.ReadOnly<CMoneyTrackEvent>());
            RequireForUpdate(moneyQuery);
            RequireForUpdate(dayQuery);
            popupArchetype = EntityManager.CreateArchetype(typeof(CMoneyPopup), typeof(CPosition),
                typeof(CLifetime), typeof(CRequiresView), typeof(CDoNotPersist));
        }

        protected override void OnUpdate()
        {
            int day = dayQuery.GetSingleton<SDay>().Day;
            if (day < 1 || Has<SPracticeMode>() || Has<SGameOver>())
            {
                ResetDay();
                return;
            }

            if (day != currentDay)
            {
                ResetDay();
                currentDay = day;
                ledger = new ServiceLedger();
            }

            var sample = World.GetExistingSystem<SampleService>();
            if (sample == null || sample.Groups.Count == 0)
                return;

            ReadCompletedCourses();
            var deliveries = World.GetExistingSystem<SampleDeliveryPatience>();
            foreach (var group in sample.Groups)
                UpdateVisit(group, sample, deliveries);

            sample.Groups.Clear();
        }

        protected override void OnStopRunning()
        {
            ResetDay();
            base.OnStopRunning();
        }

        public override void BeforeLoading(SaveSystemType systemType)
        {
            if (systemType == SaveSystemType.FullWorld)
            {
                ResetDay();
                World.GetExistingSystem<SampleService>()?.Groups.Clear();
                World.GetExistingSystem<SampleDeliveryPatience>()?.Clear();
            }

            base.BeforeLoading(systemType);
        }

        private void ResetDay()
        {
            currentDay = 0;
            ledger = null;
            visits.Clear();
        }

        private void ReadCompletedCourses()
        {
            completedCourses.Clear();
            if (courseCompletions.IsEmpty)
                return;

            using var completions = courseCompletions.ToComponentDataArray<CGroupCompleteEvent>(Allocator.Temp);
            foreach (var completion in completions)
            {
                if (!completion.IsFailure)
                    completedCourses.Add(completion.Group);
            }

            if (completedCourses.Count > 0)
                CoursePayments.ReadPendingCharges(EntityManager, pendingCharges, finalCharges);
        }

        private void UpdateVisit(SampleService.Group before, SampleService sample, SampleDeliveryPatience deliveries)
        {
            Entity group = before.CustomerGroup;
            if (!EntityManager.Exists(group))
            {
                visits.Remove(group);
                deliveries?.Take(group);
                return;
            }

            bool leaving = EntityManager.HasComponent<CGroupStartLeaving>(group)
                || EntityManager.HasComponent<CGroupLeaving>(group);
            Entity table = SampleService.DiningTable(EntityManager, group);
            bool seated = before.Table == Entity.Null && table != Entity.Null && !leaving;
            if (before.Table == Entity.Null && !seated)
                return;

            if (!visits.TryGetValue(group, out Visit visit))
            {
                visit = new Visit
                {
                    TrackedFromSeating = seated,
                    // A group shown straight to a free table never waited, which is perfect seating.
                    SeatingPatience = !seated ? (float?)null : before.Queued ? sample.QueuePatience : 1f
                };
                visits.Add(group, visit);
            }

            bool awaiting = EntityManager.HasComponent<CGroupAwaitingOrder>(group);
            if (before.AwaitingOrder && !awaiting)
            {
                float? handoffPatience = deliveries?.Take(group) ?? before.Patience;
                if (completedCourses.Contains(group))
                {
                    int bill = CoursePayments.CompletedBill(group, before.CourseReward, sample.PendingCharges, finalCharges);
                    visit.AddCourse(bill, handoffPatience);
                }
            }

            if (leaving)
            {
                // The game uses the same leaving markers for finished meals and walkouts.
                if (visit.TrackedFromSeating && visit.Bill > 0
                    && EntityManager.HasComponent<CGroupMealPhase>(group)
                    && EntityManager.GetComponentData<CGroupMealPhase>(group).Phase == MenuPhase.Complete)
                {
                    SettleVisit(visit, before);
                }

                visits.Remove(group);
                deliveries?.Take(group);
            }
        }

        private void SettleVisit(Visit visit, SampleService.Group customer)
        {
            var balance = moneyQuery.GetSingleton<SMoney>();
            var result = ledger.Settle(ServicePreferences.Current(), visit.Bill, balance.Amount,
                visit.SeatingPatience, visit.LowestHandoffPatience);
            if (result.Coins != 0)
            {
                balance.Amount += result.Coins;
                moneyQuery.SetSingleton(balance);
                int category = World.GetExistingSystem<EarningsCategory>()?.GetIdentifier() ?? 0;
                MoneyTracker.AddEvent(new EntityContext(EntityManager), category, result.Coins);
            }

            // The stock money view prints its own minus before negative values ("--1"), so fines get no popup.
            if (result.Coins > 0 && TryGetPopupPosition(customer.Table, customer.CustomerGroup, out CPosition position))
                ShowTip(position, result.Coins);

            Debug.Log($"{TipTheScalesMod.LogPrefix} Day {currentDay}, party of {customer.CustomerCount}: " +
                $"bill {visit.Bill}, seating {Percent(visit.SeatingPatience)}, food {Percent(visit.LowestHandoffPatience)}, " +
                $"streak {result.Streak}, rate {result.RatePercent:+0;-0;0}% " +
                $"= {Coins(result.ExactHundredths)}, paid {result.Coins:+0;-0;0}, jar {Coins(result.JarHundredths)}, balance {balance.Amount}.");
        }

        private static string Percent(float? share) =>
            share.HasValue ? Mathf.RoundToInt(share.Value * 100f).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%" : "n/a";

        private static string Coins(long hundredths) =>
            (hundredths / 100m).ToString("+0.00;-0.00;0.00", System.Globalization.CultureInfo.InvariantCulture);

        private bool TryGetPopupPosition(Entity table, Entity group, out CPosition position)
        {
            Entity source = table != Entity.Null && EntityManager.HasComponent<CPosition>(table) ? table : group;
            if (EntityManager.HasComponent<CPosition>(source))
            {
                position = EntityManager.GetComponentData<CPosition>(source);
                return true;
            }

            position = default;
            return false;
        }

        private void ShowTip(CPosition position, int coins)
        {
            Entity popup = EntityManager.CreateEntity(popupArchetype);
            EntityManager.SetComponentData(popup, new CMoneyPopup { Change = coins });
            // Location only, like the game's own payment popup: a rotated table would turn the coins sideways.
            EntityManager.SetComponentData(popup, new CPosition(position.Position));
            EntityManager.SetComponentData(popup, new CLifetime(1f));
            EntityManager.SetComponentData(popup, new CRequiresView { Type = ViewType.MoneyPopup });
        }
    }
}
