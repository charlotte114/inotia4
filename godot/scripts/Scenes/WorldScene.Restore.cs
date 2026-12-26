using System;
using System.Threading.Tasks;
using Godot;
using Inotia4.Application;
using Inotia4.Domain;
using Inotia4.Domain.World;
using Inotia4.Ui;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private bool _loadingFromMenu;

    private PreparedSavedGame PrepareSlot(SaveSlotRef reference)
    {
        return _saveSlots.Inspect(reference) switch
        {
            SlotReading.Ok ok => SavedGameUpgrades.PrepareSavedGame(ok.Game, _loader.StoryClasses, _loader.World),
            SlotReading.Unreadable bad => throw new InvalidOperationException(bad.Reason),
            _ => throw new InvalidOperationException("这个存档槽是空的。"),
        };
    }

    // 标题页和 --continue 已按存档职业创建了新角色，直接进入地图。
    private string? LoadFromSlot(SaveSlotRef reference)
    {
        try
        {
            var prepared = PrepareSlot(reference);
            var world = ReadWorldSnapshot(prepared.Game);
            SaveGameStore.RestoreSaveGame(_session, prepared.Game);
            _pendingWorldRestore = world;
            RefreshCharacterFromBag();
            ApplyPlayerOutfit();
            ResetCombatRuntimeForRestore();
            EnterSavedMap(prepared);
            _currentSaveSlot = reference.IsAuto ? null : reference;
            return null;
        }
        catch (Exception error)
        {
            return LoadFailure(error);
        }
    }

    private void RejectStartupLoad(string reason)
    {
        // 读档失败不能继续走开局流程，否则进图和切后台都会把自动槽写成新游戏。
        _autoSaver?.Suspend();
        ProcessMode = ProcessModeEnum.Disabled;
        if (TitleResume is { } slot && GetParent() is Main main)
        {
            main.ReturnToSaveSlots(this, $"读取{SaveGameStore.SaveSlotLabel(slot)}失败。\n{reason}");
            return;
        }
        GD.PrintErr($"[continue] 读档失败，{reason}");
        QuitGame(1);
    }

    private void EnterSavedMap(PreparedSavedGame prepared)
    {
        _skipMapEntryAutoSave = true;
        LoadMap(prepared.MapId, new Vec2((float)prepared.X, (float)prepared.Y), prepared.Facing);
        _loadedFromSave = true;
    }

    // 游戏内读档要能退回原进度。主角职业在建卡时固定，所以先按存档建新场景，
    // 两边只共用内容目录和按引用计数的贴图。等地图、伙伴和战斗现场全就绪再交接。
    private async Task<string?> LoadFromMenuAsync(SaveSlotRef reference)
    {
        if (_loadingWorld) return "正在切换地图，请稍后重试。";
        var previousMode = ProcessMode;
        var previousSound = PanelGfx.UiSound;
        WorldScene? next = null;
        try
        {
            var incoming = PrepareSlot(reference);
            next = new WorldScene
            {
                _loadingFromMenu = true,
                _loader = _loader,
                _textures = _textures,
                _saveSlots = _saveSlots,
                _currentSaveSlot = reference.IsAuto ? null : reference,
                TitleRequest = TitleRequest,
            };
            _loadingWorld = true;
            ProcessMode = ProcessModeEnum.Disabled;
            var parent = GetParent();
            parent.AddChild(next);
            await next.SetUpWorld(incoming);
            if (parent is Main main) main.AdoptLoadedWorld(this, next);
            else if (GetTree().CurrentScene == this) GetTree().CurrentScene = next;
            QueueFree();
            return null;
        }
        catch (Exception error)
        {
            next?.QueueFree();
            ProcessMode = previousMode;
            _loadingWorld = false;
            _camera.MakeCurrent();
            PanelGfx.UiSound = previousSound;
            return LoadFailure(error);
        }
    }

    private static string LoadFailure(Exception error)
    {
        GD.PushWarning("读档失败：", error.Message);
        return error is InvalidOperationException ? error.Message : "存档内容无法读取，请尝试其他存档。";
    }
}
