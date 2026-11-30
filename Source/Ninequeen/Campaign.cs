// 9queen 战斗内核 · 战役层（地域压制）
// 一张大陆地图，9 个领，每领 9 关，共 81 关。清空一个领的 9 关 = 压制该领，解锁相邻领。

using System;
using System.Collections.Generic;

namespace Ninequeen.Battle
{
    public sealed class RegionSpec
    {
        public string id = "";
        public string name = "";
        public string princessId = "";
        public string faction = "";

        /// <summary>大地图上的格坐标，用于画领地。</summary>
        public int mapX;
        public int mapY;

        /// <summary>相邻领的 id，双向配置。</summary>
        public List<string> neighbors = new List<string>();

        /// <summary>该领的关卡，按顺序解锁；9 关打完算压制。</summary>
        public List<StageSpec> stages = new List<StageSpec>();

        public bool isStart;
    }

    public sealed class CampaignSpec
    {
        public string title = "";
        public List<RegionSpec> regions = new List<RegionSpec>();

        public RegionSpec FindRegion(string regionId)
        {
            for (int i = 0; i < regions.Count; i++)
            {
                if (string.Equals(regions[i].id, regionId, StringComparison.Ordinal))
                    return regions[i];
            }
            return null;
        }

        public StageSpec FindStage(string stageId)
        {
            for (int i = 0; i < regions.Count; i++)
            {
                RegionSpec region = regions[i];
                for (int s = 0; s < region.stages.Count; s++)
                {
                    if (string.Equals(region.stages[s].id, stageId, StringComparison.Ordinal))
                        return region.stages[s];
                }
            }
            return null;
        }

        /// <summary>内容自检：id 唯一、邻接对称、每领至少一关。</summary>
        public List<string> Validate()
        {
            var errors = new List<string>();
            var regionIds = new HashSet<string>(StringComparer.Ordinal);
            var stageIds = new HashSet<string>(StringComparer.Ordinal);

            for (int i = 0; i < regions.Count; i++)
            {
                RegionSpec region = regions[i];
                if (string.IsNullOrEmpty(region.id))
                    errors.Add("第 " + i + " 个领缺少 id。");
                else if (!regionIds.Add(region.id))
                    errors.Add("领 id 重复：" + region.id);

                if (region.stages.Count == 0)
                    errors.Add("领 " + region.id + " 没有关卡。");

                for (int s = 0; s < region.stages.Count; s++)
                {
                    StageSpec stage = region.stages[s];
                    if (string.IsNullOrEmpty(stage.id))
                        errors.Add("领 " + region.id + " 的第 " + (s + 1) + " 关缺少 id。");
                    else if (!stageIds.Add(stage.id))
                        errors.Add("关卡 id 重复：" + stage.id);
                }
            }

            for (int i = 0; i < regions.Count; i++)
            {
                RegionSpec region = regions[i];
                for (int n = 0; n < region.neighbors.Count; n++)
                {
                    string neighborId = region.neighbors[n];
                    RegionSpec neighbor = FindRegion(neighborId);
                    if (neighbor == null)
                    {
                        errors.Add("领 " + region.id + " 的邻接 " + neighborId + " 不存在。");
                        continue;
                    }
                    if (!neighbor.neighbors.Contains(region.id))
                        errors.Add("邻接不对称：" + region.id + " -> " + neighborId);
                }
            }

            int starts = 0;
            for (int i = 0; i < regions.Count; i++)
            {
                if (regions[i].isStart)
                    starts++;
            }
            if (starts != 1)
                errors.Add("起始领必须恰好一个，实际 " + starts + " 个。");

            return errors;
        }
    }

    public sealed class CampaignState
    {
        private readonly HashSet<string> clearedStages = new HashSet<string>(StringComparer.Ordinal);

        public CampaignSpec Spec { get; private set; }

        public CampaignState(CampaignSpec spec)
        {
            Spec = spec ?? throw new ArgumentNullException(nameof(spec));
        }

        public bool IsStageCleared(string stageId)
        {
            return clearedStages.Contains(stageId);
        }

        public int ClearedStageCount
        {
            get { return clearedStages.Count; }
        }

        public int TotalStageCount
        {
            get
            {
                int total = 0;
                for (int i = 0; i < Spec.regions.Count; i++)
                    total += Spec.regions[i].stages.Count;
                return total;
            }
        }

        public bool IsRegionConquered(string regionId)
        {
            RegionSpec region = Spec.FindRegion(regionId);
            if (region == null || region.stages.Count == 0)
                return false;

            for (int i = 0; i < region.stages.Count; i++)
            {
                if (!clearedStages.Contains(region.stages[i].id))
                    return false;
            }
            return true;
        }

        public int ConqueredRegionCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < Spec.regions.Count; i++)
                {
                    if (IsRegionConquered(Spec.regions[i].id))
                        count++;
                }
                return count;
            }
        }

        /// <summary>起始领始终开放；其余领只要有一个邻接领被压制就开放。</summary>
        public bool IsRegionUnlocked(string regionId)
        {
            RegionSpec region = Spec.FindRegion(regionId);
            if (region == null)
                return false;
            if (region.isStart)
                return true;

            for (int i = 0; i < region.neighbors.Count; i++)
            {
                if (IsRegionConquered(region.neighbors[i]))
                    return true;
            }
            return false;
        }

        /// <summary>领内关卡按顺序推进：第一关随领开放，之后要前一关已清。</summary>
        public bool IsStageUnlocked(string regionId, int index)
        {
            RegionSpec region = Spec.FindRegion(regionId);
            if (region == null || index < 0 || index >= region.stages.Count)
                return false;
            if (!IsRegionUnlocked(regionId))
                return false;
            if (index == 0)
                return true;
            return clearedStages.Contains(region.stages[index - 1].id);
        }

        public bool CanPlay(string regionId, int index)
        {
            return IsStageUnlocked(regionId, index);
        }

        public bool Complete(string stageId)
        {
            StageSpec stage = Spec.FindStage(stageId);
            if (stage == null)
                return false;
            return clearedStages.Add(stageId);
        }

        /// <summary>当前可打的所有关卡，按领顺序与关卡顺序排列。</summary>
        public List<StageSpec> AvailableStages()
        {
            var list = new List<StageSpec>();
            for (int r = 0; r < Spec.regions.Count; r++)
            {
                RegionSpec region = Spec.regions[r];
                for (int s = 0; s < region.stages.Count; s++)
                {
                    if (IsStageUnlocked(region.id, s))
                        list.Add(region.stages[s]);
                }
            }
            return list;
        }

        /// <summary>下一个该打的关卡（用于“继续游戏”），没有则返回 null。</summary>
        public StageSpec NextStage()
        {
            for (int r = 0; r < Spec.regions.Count; r++)
            {
                RegionSpec region = Spec.regions[r];
                for (int s = 0; s < region.stages.Count; s++)
                {
                    if (!clearedStages.Contains(region.stages[s].id) && IsStageUnlocked(region.id, s))
                        return region.stages[s];
                }
            }
            return null;
        }
    }
}
