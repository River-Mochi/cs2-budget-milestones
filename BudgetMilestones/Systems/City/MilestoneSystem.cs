// <copyright file="MilestoneSystem.cs" company="River-Mochi">
// Copyright (c) 2026 River-Mochi. All rights reserved.
// Licensed under the MIT License. You may not use this file except in compliance with this License.
// See LICENSE file in the project root for full license information.
// This notice and the MIT License notice must be kept with
// all copies or substantial portions of this code.
// ================= </copyright> ======================

// File: Systems/City/MilestoneSystem.cs
// Purpose: Applies the custom milestone setting and optional milestone cash-reward suppression.

namespace BudgetMilestones.Systems
{
    using System.Collections.Generic;

    using Colossal.Serialization.Entities;

    using CS2Shared.RiverMochi;

    using Game;
    using Game.City;
    using Game.Common;
    using Game.Prefabs;
    using Game.SceneFlow;
    using Game.Simulation;

    using Unity.Collections;
    using Unity.Entities;
    using Unity.Mathematics;

    public partial class MilestoneSystem : GameSystemBase
    {
        private readonly Dictionary<int, int> m_OriginalMoneyRewards = new();

        private EntityArchetype m_UnlockEventArchetype;
        private EntityQuery m_MilestoneLevelGroup;
        private EntityQuery m_MilestoneGroup;
        private CitySystem m_CitySystem = null!;
        private bool m_HasCachedMoneyRewards;
        private bool m_AppliedDisableMoneyRewards;

        protected override void OnCreate()
        {
            base.OnCreate();

            m_CitySystem =
                World.GetOrCreateSystemManaged<CitySystem>();

            m_UnlockEventArchetype =
                EntityManager.CreateArchetype(
                    new ComponentType[]
                    {
                        ComponentType.ReadWrite<Event>(),
                        ComponentType.ReadWrite<Unlock>(),
                    });

            m_MilestoneLevelGroup =
                GetEntityQuery(
                    new ComponentType[]
                    {
                        ComponentType.ReadWrite<MilestoneLevel>(),
                    });

            m_MilestoneGroup =
                GetEntityQuery(
                    new ComponentType[]
                    {
                        ComponentType.ReadOnly<MilestoneData>(),
                    });

            RequireForUpdate(m_MilestoneLevelGroup);
            RequireForUpdate(m_MilestoneGroup);
        }

        protected override void OnDestroy()
        {
            RestoreMilestoneMoneyRewards();
            base.OnDestroy();
        }

        protected override void OnGameLoaded(
            Context serializationContext)
        {
            base.OnGameLoaded(serializationContext);

            // If this world already had cached values, restore them before taking a fresh
            // snapshot for newly loaded city.
            RestoreMilestoneMoneyRewards();
            CacheMilestoneMoneyRewards();
            ApplyMilestoneMoneyRewardSetting(force: true);

            if (GameManager.instance.gameMode == GameMode.Game)
            {
                ApplyConfiguredMilestone();
            }
        }

        protected override void OnUpdate()
        {
            if (GameManager.instance.gameMode != GameMode.Game || !m_HasCachedMoneyRewards)
            {
                return;
            }

            ApplyMilestoneMoneyRewardSetting(force: false);
        }

        private void CacheMilestoneMoneyRewards()
        {
            m_OriginalMoneyRewards.Clear();

            NativeArray<MilestoneData> milestoneData =
                m_MilestoneGroup.ToComponentDataArray<MilestoneData>(
                    Allocator.Temp);

            try
            {
                for (int i = 0; i < milestoneData.Length; i++)
                {
                    MilestoneData milestone = milestoneData[i];
                    m_OriginalMoneyRewards[milestone.m_Index] = milestone.m_Reward;
                }

                m_HasCachedMoneyRewards = milestoneData.Length > 0;
            }
            finally
            {
                milestoneData.Dispose();
            }
        }

        private void ApplyMilestoneMoneyRewardSetting(bool force)
        {
            if (!m_HasCachedMoneyRewards)
            {
                return;
            }

            bool disable = BMSettings.Instance.DisableMilestoneMoneyRewards;
            if (!force && disable == m_AppliedDisableMoneyRewards)
            {
                return;
            }

            NativeArray<Entity> milestoneEntities =
                m_MilestoneGroup.ToEntityArray(Allocator.Temp);

            NativeArray<MilestoneData> milestoneData =
                m_MilestoneGroup.ToComponentDataArray<MilestoneData>(
                    Allocator.Temp);

            int changedCount = 0;

            try
            {
                for (int i = 0; i < milestoneData.Length; i++)
                {
                    MilestoneData milestone = milestoneData[i];
                    if (!m_OriginalMoneyRewards.TryGetValue(
                            milestone.m_Index,
                            out int originalReward))
                    {
                        continue;
                    }

                    int desiredReward = disable ? 0 : originalReward;
                    if (milestone.m_Reward == desiredReward)
                    {
                        continue;
                    }

                    milestone.m_Reward = desiredReward;
                    EntityManager.SetComponentData(
                        milestoneEntities[i],
                        milestone);

                    if (!EntityManager.HasComponent<BatchesUpdated>(
                            milestoneEntities[i]))
                    {
                        EntityManager.AddComponent<BatchesUpdated>(
                            milestoneEntities[i]);
                    }

                    changedCount++;
                }
            }
            finally
            {
                milestoneEntities.Dispose();
                milestoneData.Dispose();
            }

            m_AppliedDisableMoneyRewards = disable;

            // Report only when milestone rewards are actually rewritten. OnGameLoaded
            // calls this on every load, main menu transitions included, so
            // logging unconditionally claimed "restored" when nothing was suppressed.
            if (changedCount == 0)
            {
                return;
            }

            LogUtils.Info(() =>
                disable
                    ? "Milestone money rewards disabled."
                    : "Milestone money rewards restored.");
        }

        private void RestoreMilestoneMoneyRewards()
        {
            if (!m_HasCachedMoneyRewards)
            {
                return;
            }

            NativeArray<Entity> milestoneEntities =
                m_MilestoneGroup.ToEntityArray(Allocator.Temp);

            NativeArray<MilestoneData> milestoneData =
                m_MilestoneGroup.ToComponentDataArray<MilestoneData>(
                    Allocator.Temp);

            try
            {
                for (int i = 0; i < milestoneData.Length; i++)
                {
                    MilestoneData milestone = milestoneData[i];
                    if (!m_OriginalMoneyRewards.TryGetValue(
                            milestone.m_Index,
                            out int originalReward) ||
                        milestone.m_Reward == originalReward)
                    {
                        continue;
                    }

                    milestone.m_Reward = originalReward;
                    EntityManager.SetComponentData(
                        milestoneEntities[i],
                        milestone);

                    if (!EntityManager.HasComponent<BatchesUpdated>(
                            milestoneEntities[i]))
                    {
                        EntityManager.AddComponent<BatchesUpdated>(
                            milestoneEntities[i]);
                    }
                }
            }
            finally
            {
                milestoneEntities.Dispose();
                milestoneData.Dispose();
            }

            m_OriginalMoneyRewards.Clear();
            m_HasCachedMoneyRewards = false;
            m_AppliedDisableMoneyRewards = false;
        }

        private void ApplyConfiguredMilestone()
        {
            int requestedMilestone = BMSettings.Instance.MilestoneLevel;
            if (requestedMilestone < 0)
            {
                return;
            }

            NativeArray<Entity> milestoneEntities =
                m_MilestoneGroup.ToEntityArray(
                    Allocator.TempJob);

            NativeArray<MilestoneData> milestoneData =
                m_MilestoneGroup.ToComponentDataArray<MilestoneData>(
                    Allocator.TempJob);

            try
            {
                MilestoneLevel milestoneLevel =
                    m_MilestoneLevelGroup
                        .GetSingleton<MilestoneLevel>();

                int previousMilestone = milestoneLevel.m_AchievedMilestone;

                // Entity query order not guaranteed, so array position must never
                // be treated as milestone index. Map m_Index -> array position once and
                // walk indices in ascending order instead.
                if (!TryBuildMilestonePositions(
                        milestoneData,
                        out Dictionary<int, int> positionByIndex,
                        out int firstMilestoneIndex))
                {
                    return;
                }

                if (!TryGetTargetMilestone(
                        milestoneData.Length,
                        firstMilestoneIndex,
                        requestedMilestone,
                        previousMilestone,
                        out int targetMilestone))
                {
                    return;
                }

                // Nothing is written to the city unless every milestone we are about to
                // unlock is actually present.
                if (!HasMilestoneRange(
                        positionByIndex,
                        previousMilestone + 1,
                        targetMilestone))
                {
                    return;
                }

                PlayerMoney playerMoney =
                    EntityManager.GetComponentData<PlayerMoney>(
                        m_CitySystem.City);

                Creditworthiness creditworthiness =
                    EntityManager.GetComponentData<Creditworthiness>(
                        m_CitySystem.City);

                DevTreePoints devTreePoints =
                    EntityManager.GetComponentData<DevTreePoints>(
                        m_CitySystem.City);

                XP xp =
                    EntityManager.GetComponentData<XP>(
                        m_CitySystem.City);

                int unlockedCount = 0;

                for (int index = previousMilestone + 1;
                     index <= targetMilestone;
                     index++)
                {
                    int position = positionByIndex[index];

                    QueueMilestoneUnlock(
                        milestoneEntities[position]);

                    milestoneLevel.m_AchievedMilestone =
                        math.max(
                            milestoneLevel.m_AchievedMilestone,
                            index);

                    ApplyMilestoneRewards(
                        milestoneData[position],
                        ref playerMoney,
                        ref creditworthiness,
                        ref devTreePoints,
                        ref xp);

                    unlockedCount++;
                }

                m_MilestoneLevelGroup.SetSingleton(
                    milestoneLevel);

                EntityManager.SetComponentData(
                    m_CitySystem.City,
                    playerMoney);

                EntityManager.SetComponentData(
                    m_CitySystem.City,
                    creditworthiness);

                EntityManager.SetComponentData(
                    m_CitySystem.City,
                    devTreePoints);

                EntityManager.SetComponentData(
                    m_CitySystem.City,
                    xp);

                int finalMilestone = milestoneLevel.m_AchievedMilestone;
                int unlocked = unlockedCount;

                LogUtils.Info(
                    () =>
                        "Custom milestone applied. " +
                        $"Previous: {previousMilestone}, " +
                        $"requested: {requestedMilestone + 1}, " +
                        $"final: {finalMilestone}, " +
                        $"unlocked: {unlocked}.");
            }
            finally
            {
                if (milestoneEntities.IsCreated)
                {
                    milestoneEntities.Dispose();
                }

                if (milestoneData.IsCreated)
                {
                    milestoneData.Dispose();
                }
            }
        }

        /// <summary>
        /// Maps every milestone index to its position in the query arrays, so entity and
        /// component data stay paired without depending on query order. Fails when the
        /// milestone set is empty or contains a duplicate index.
        /// </summary>
        private static bool TryBuildMilestonePositions(
            NativeArray<MilestoneData> milestoneData,
            out Dictionary<int, int> positionByIndex,
            out int firstMilestoneIndex)
        {
            positionByIndex = new Dictionary<int, int>(milestoneData.Length);
            firstMilestoneIndex = 0;

            if (milestoneData.Length == 0)
            {
                LogUtils.Warn(
                    "Custom milestone skipped: no milestone prefabs were found; " +
                    "city left unchanged.");

                return false;
            }

            int minIndex = int.MaxValue;

            for (int i = 0; i < milestoneData.Length; i++)
            {
                int index = milestoneData[i].m_Index;

                if (positionByIndex.ContainsKey(index))
                {
                    LogUtils.Warn(
                        $"Custom milestone skipped: duplicate milestone index {index}; " +
                        "city left unchanged.");

                    return false;
                }

                positionByIndex[index] = i;
                minIndex = math.min(minIndex, index);
            }

            firstMilestoneIndex = minIndex;
            return true;
        }

        /// <summary>
        /// Converts the zero-based saved setting into the highest milestone index to
        /// reach, keeping existing MilestoneLevel + 1 conversion for saved settings.
        /// </summary>
        private static bool TryGetTargetMilestone(
            int milestoneCount,
            int firstMilestoneIndex,
            int requestedMilestone,
            int achievedMilestone,
            out int targetMilestone)
        {
            targetMilestone =
                firstMilestoneIndex +
                math.min(requestedMilestone + 1, milestoneCount) -
                1;

            return achievedMilestone < targetMilestone;
        }

        private static bool HasMilestoneRange(
            Dictionary<int, int> positionByIndex,
            int firstIndex,
            int lastIndex)
        {
            for (int index = firstIndex; index <= lastIndex; index++)
            {
                if (positionByIndex.ContainsKey(index))
                {
                    continue;
                }

                LogUtils.Warn(
                    $"Custom milestone skipped: milestone index {index} is missing from " +
                    $"the requested range {firstIndex}-{lastIndex}; city left unchanged.");

                return false;
            }

            return true;
        }

        private void QueueMilestoneUnlock(
            Entity milestoneEntity)
        {
            Entity entity =
                EntityManager.CreateEntity(
                    m_UnlockEventArchetype);

            EntityManager.SetComponentData(
                entity,
                new Unlock(milestoneEntity));
        }

        private static void ApplyMilestoneRewards(
            MilestoneData milestoneData,
            ref PlayerMoney playerMoney,
            ref Creditworthiness creditworthiness,
            ref DevTreePoints devTreePoints,
            ref XP xp)
        {
            // m_Reward is zero while Disable Milestone Money Rewards is enabled.
            playerMoney.Add(
                milestoneData.m_Reward);

            creditworthiness.m_Amount +=
                milestoneData.m_LoanLimit;

            devTreePoints.m_Points +=
                milestoneData.m_DevTreePoints;

            xp.m_XP =
                milestoneData.m_XpRequried;
        }
    }
}
