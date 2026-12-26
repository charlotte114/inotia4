using System;
using System.Linq;
using System.Text.Json;
using Godot;
using Inotia4.Domain.Story;
using Inotia4.Domain.World;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    /// <summary>
    /// 每物理帧检查一次剧情触发器。不能降频：region 触发区可能只有 16 像素宽，
    /// 玩家 133 像素／秒走过去只要 0.12 秒，轮询会整段漏掉。
    /// 事件条件在建表时预读，逐帧检查仍然读取当前任务、选择和事件状态。
    /// 顺序即内容顺序，先看地点再看条件，谁先满足谁先演。
    /// </summary>
    private void UpdateTriggers()
    {
        // 演出进行中不再起新剧本：两段演出并行会各自从同一个导演里取步，
        // 先结束的那条会提前收尾提交，后一条就演在已释放的舞台上。
        // 演出期间的触发由 _Process 里的 CollectDeferredTriggers 收进待办，收尾后补演。
        if (_storyPlaying || _storyResumeQueued || _waitingEncounter is not null) return;

        if (_deferredTriggers.Count > 0 && DrainDeferredTriggers()) return;

        foreach (var trigger in _loader.Campaign.EventTable.Triggers)
        {
            if (!trigger.Repeat &&
                (_journal.EventStarted(trigger.Id) || _journal.EventDone(trigger.Id))) continue;

            var place = TriggerPlaceMatches(trigger);

            if (trigger.Source is "region" or "near")
            {
                if (!place)
                {
                    _triggerOccupancy.Remove(trigger.Id);
                    continue;
                }

                if (!_triggerOccupancy.Add(trigger.Id)) continue;
                // 占用只防「每帧重复上报」，资格（任务进行中之类）还是要过的：
                // 占着但条件不成立的事件不能起演。
                if (trigger.Condition.ValueKind == JsonValueKind.Object && !_story.MeetsTriggerCondition(trigger)) continue;
            }
            else if (trigger.Source is "quest" or "choice" or "event")
            {
                if (trigger.Condition.ValueKind != JsonValueKind.Object)
                {
                    if (!place) continue;
                }
                else if (!_story.MeetsTriggerCondition(trigger))
                {
                    _triggerConditionHeld.Remove(trigger.Id);
                    continue;
                }
                else if (!_triggerConditionHeld.Add(trigger.Id))
                {
                    continue;
                }
            }
            else if (!place)
            {
                continue;
            }

            _journal.MarkEventStarted(trigger.Id);
            _debugTriggerFires += 1;
            if (trigger.Source == "battle" && trigger.Key.StartsWith("defeat:", StringComparison.Ordinal))
                _pendingDefeats.Remove(trigger.Key["defeat:".Length..]);
            GD.Print($"[trigger] {trigger.Id}（{trigger.Source}）→ {trigger.Script}");
            PlayStory(trigger.Script, trigger.Id);
            return;
        }
    }

    private void CollectDeferredTriggers()
    {
        if ((_deferScanFrames++ & 7) != 0) return;

        foreach (var trigger in _loader.Campaign.EventTable.Triggers)
        {
            if (trigger.Source is not ("region" or "near" or "quest" or "choice" or "event")) continue;
            if (trigger.Id == _storyEventId) continue;
            if (_triggerOccupancy.Contains(trigger.Id) || _triggerConditionHeld.Contains(trigger.Id)) continue;
            if (!trigger.Repeat && (_journal.EventStarted(trigger.Id) || _journal.EventDone(trigger.Id))) continue;
            if (trigger.Condition.ValueKind == JsonValueKind.Object && !_story.MeetsTriggerCondition(trigger)) continue;
            if (!TriggerPlaceMatches(trigger)) continue;
            _deferredTriggers.Add(trigger.Id);
        }
    }

    private bool DrainDeferredTriggers()
    {
        foreach (var id in _deferredTriggers.ToList())
        {
            _deferredTriggers.Remove(id);
            var trigger = _loader.Campaign.EventTable.Triggers.FirstOrDefault(value => value.Id == id);
            if (trigger is null || trigger.Id == _storyEventId) continue;
            if (_triggerOccupancy.Contains(id) || _triggerConditionHeld.Contains(id)) continue;
            if (!trigger.Repeat && (_journal.EventStarted(id) || _journal.EventDone(id))) continue;
            if (trigger.Condition.ValueKind == JsonValueKind.Object && !_story.MeetsTriggerCondition(trigger)) continue;
            if (!TriggerPlaceMatches(trigger)) continue;

            // 与正常路径一样记账：region/near 占住、条件类记边沿，否则下一帧还会再派一次。
            if (trigger.Source is "region" or "near") _triggerOccupancy.Add(id);
            else _triggerConditionHeld.Add(id);

            _journal.MarkEventStarted(id);
            _debugTriggerFires += 1;
            GD.Print($"[trigger] {id}（{trigger.Source}，演出期间排队）→ {trigger.Script}");
            PlayStory(trigger.Script, id);
            return true;
        }

        return false;
    }

    private bool TriggerPlaceMatches(StoryEventTrigger trigger)
    {
        switch (trigger.Source)
        {
            case "start":
                return false;

            case "region":
            {
                if (trigger.Map.Length > 0 && trigger.Map != _map.Id) return false;
                if (trigger.Region is not { } region) return false;

                // 与出口同口径：16×16 脚底方框与区域相交就算踩进去，
                // 否则贴着区域边缘走会漏触发。
                var foot = ControlPosition;
                return foot.X + FootRadius > region.X && foot.X - FootRadius < region.X + region.Width &&
                       foot.Y + FootRadius > region.Y && foot.Y - FootRadius < region.Y + region.Height;
            }

            case "map-entry":
                return trigger.Map.Length == 0 || trigger.Map == _map.Id;

            case "near":
            {
                foreach (var npc in _npcs)
                {
                    if (trigger.Near.Length == 0 || npc.ActorId != trigger.Near) continue;
                    if (trigger.NearCharacterId is { Length: > 0 } wanted && npc.CharacterId != wanted) continue;
                    if (npc.Node is null || !IsInstanceValid(npc.Node) || !npc.Node.Visible) continue;

                    var target = new Vec2(npc.Node.Position.X, npc.Node.Position.Y);
                    if (ChestReach.NearInteractive(ControlPosition, target, blocking: true)) return true;
                }

                return false;
            }

            case "battle":
            {
                const string defeatPrefix = "defeat:";
                if (!trigger.Key.StartsWith(defeatPrefix, StringComparison.Ordinal)) return false;
                if (trigger.Map.Length > 0 && trigger.Map != _map.Id) return false;
                return _pendingDefeats.Contains(trigger.Key[defeatPrefix.Length..]);
            }

            default:
            {
                if (trigger.Spots.Count > 0)
                {
                    foreach (var spot in trigger.Spots)
                        if (spot.Map.Length == 0 || spot.Map == _map.Id)
                            return true;

                    return false;
                }

                return true;
            }
        }
    }
}
