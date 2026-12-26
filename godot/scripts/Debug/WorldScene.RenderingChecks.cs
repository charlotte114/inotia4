using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Godot;
using Inotia4.Domain.Combat;
using Inotia4.Domain.Content;
using Inotia4.Domain.World;
using Inotia4.Rendering;

namespace Inotia4.Scenes;

public partial class WorldScene
{
    private void RunLayerCheck()
    {
        // 添加切片后创建者就释放临时引用，动画帧本身仍须持有可读的贴图。
        static bool HasFrameTextures(AnimatedSprite2D layer)
        {
            var frames = layer.SpriteFrames;
            var count = frames.GetFrameCount("default");
            for (var index = 0; index < count; index++)
            {
                using var frame = frames.GetFrameTexture("default", index);
                if (frame is not AtlasTexture { Atlas: { } sheet } slice || !IsInstanceValid(sheet) ||
                    slice.GetWidth() <= 0 || slice.GetHeight() <= 0) return false;
            }
            return count > 0;
        }

        var ok = true;
        var multi = _loader.Battle.Enemies
            .Select(enemy => (enemy, clip: enemy.Actor.Clips.FirstOrDefault(pair => pair.Value.Layers.Length > 1)))
            .Where(pair => pair.clip.Value is not null)
            .ToArray();

        GD.Print($"[layercheck] 层数大于一的怪：{multi.Length} 只");
        ok &= multi.Length > 0;

        foreach (var (enemy, clip) in multi.Take(4))
        {
            var node = new ActorNode { Name = $"layer-{enemy.Id}" };
            AddChild(node);
            node.Setup(enemy.Actor, _textures);

            var visual = node.Visual;
            visual.Play(clip.Key);

            var expected = clip.Value.Layers;
            ok &= visual.LayerCount == expected.Length;
            ok &= visual.HasArtwork;

            visual.Frame = 2;
            ok &= visual.Layers.All(layer => layer.Frame == 2);
            ok &= visual.Layers.All(layer => layer.Offset == visual.Offset);
            ok &= visual.Layers.Select(MaterialTier).SequenceEqual(expected.Select(layer => BlendTier(layer.Blend)));

            // 每层的帧数要跟片段一致，且各层用的是不同的贴图（不然叠出来的还是第一层）。
            ok &= visual.Layers.All(layer => layer.SpriteFrames.GetFrameCount("default") == clip.Value.Frames);
            ok &= visual.Layers.All(HasFrameTextures);
            ok &= visual.LayerFiles.Distinct().Count() == visual.LayerCount;
            ok &= visual.LayerFiles.SequenceEqual(expected.Select(layer => layer.File));

            GD.Print($"[layercheck] {enemy.Id}／{clip.Key}：层数 {visual.LayerCount}/{expected.Length}，" +
                     $"混合 {string.Join(",", expected.Select(layer => layer.Blend))}，" +
                     $"帧号同步 {visual.Layers.All(layer => layer.Frame == 2)}，" +
                     $"锚点 {visual.Offset.X:F0},{visual.Offset.Y:F0}");

            node.QueueFree();
        }

        // 换装合成出来的片段只有 key、没有文件：换动作时同样要整批重建图层，
        // 否则人物会一直停在最先建出来的那套帧上（待机 14 帧、行走 8 帧，一眼可辨）。
        if (_player is { } player &&
            player.Definition.Clips.GetValueOrDefault("idle-south") is { Layers.Length: > 0 } idleClip &&
            player.Definition.Clips.GetValueOrDefault("walk-south") is { Layers.Length: > 0 } walkClip)
        {
            player.Visual.Play("idle-south");
            var idleFrames = player.Visual.Layers.Count > 0
                ? player.Visual.Layers[0].SpriteFrames.GetFrameCount("default")
                : 0;
            player.Visual.Play("walk-south");
            var walkFrames = player.Visual.Layers.Count > 0
                ? player.Visual.Layers[0].SpriteFrames.GetFrameCount("default")
                : 0;
            var composed = idleClip.Layers[0].File.Length == 0 && walkClip.Layers[0].File.Length == 0;

            ok &= idleFrames == idleClip.Frames && walkFrames == walkClip.Frames;
            GD.Print($"[layercheck] 主角换动作：待机 {idleFrames}/{idleClip.Frames} 帧 → " +
                     $"行走 {walkFrames}/{walkClip.Frames} 帧，合成片段={composed}");
            player.Visual.Play("idle-south");
        }

        var swingClip = BattleContent.EffectClip("sword-swing", "south");
        var swing = swingClip is null ? null : EffectSprite.Create(swingClip, _mapLease!, 0f, 0f);
        if (swing is null)
        {
            ok = false;
            GD.Print("[layercheck] 找不到 sword-swing／south，特效混合没法验");
        }
        else
        {
            var effectLayers = swing.GetChildren().OfType<AnimatedSprite2D>().ToArray();
            var anyScreenShader = effectLayers.Any(layer => ScreenBlend.IsScreen(layer.Material));
            var anyAdd = effectLayers.Any(layer =>
                layer.Material is CanvasItemMaterial { BlendMode: CanvasItemMaterial.BlendModeEnum.Add });
            ok &= effectLayers.Length > 0 && !anyScreenShader && anyAdd;
            ok &= effectLayers.All(HasFrameTextures);
            GD.Print($"[layercheck] 特效 screen 层：{effectLayers.Length} 层，" +
                     $"读屏着色器 {(anyScreenShader ? "有（错）" : "无")}，加法近似 {(anyAdd ? "有" : "无（错）")}");
            swing.QueueFree();
        }

        GD.Print($"[layercheck] 多层人物片段可用={ok}");
        QuitGame(ok ? 0 : 1);
    }

    private void RunColorCheck()
    {
        var ok = true;
        var multi = _loader.Battle.Enemies
            .Select(enemy => (enemy, clip: enemy.Actor.Clips.FirstOrDefault(pair => pair.Value.Layers.Length > 1)))
            .Where(pair => pair.clip.Value is not null)
            .ToArray();
        if (multi.Length == 0)
        {
            GD.Print("[colorcheck] 找不到多层片段的怪");
            QuitGame(1);
            return;
        }

        var (enemy, clip) = multi.First();
        var node = new ActorNode { Name = $"color-{enemy.Id}" };
        AddChild(node);
        node.Setup(enemy.Actor, _textures);

        var visual = node.Visual;
        visual.Play(clip.Key);

        var colors = new[] { new BuffColor { Red = 100, Green = 0, Blue = 0 } };
        visual.PaintStatus(colors, 0);

        for (var index = 0; index < visual.LayerCount; index++)
        {
            var layer = visual.Layers[index];
            var blend = clip.Value.Layers[index].Blend;
            var material = layer.Material as ShaderMaterial;
            if (material is null)
            {
                ok = false;
                continue;
            }

            var row = (Vector3)material.GetShaderParameter("row_r")!;
            var offset = (Vector3)material.GetShaderParameter("offset")!;
            var additive = blend is "add" or "screen";
            var expectedRow = additive ? 1f + 100f / 255f : 1f - 100f / 255f;
            var expectedOffset = additive ? 0f : 100f;
            ok &= Mathf.IsEqualApprox(row.X, expectedRow) && Mathf.IsEqualApprox(offset.X, expectedOffset);

            GD.Print($"[colorcheck] {enemy.Id}／{clip.Key} 第 {index} 层（{blend}）：" +
                     $"行 {row.X:F3}，偏移 {offset.X:F1}");
        }

        visual.PaintStatus(null, 0);
        ok &= visual.Layers.All(layer => layer.Material is not ShaderMaterial ||
                                         ScreenBlend.IsScreen(layer.Material));

        visual.PaintStatus(colors, 0);
        visual.FlashStatus();
        if (visual.Layers[0].Material is ShaderMaterial flashed)
        {
            var row = (Vector3)flashed.GetShaderParameter("row_r")!;
            var offset = (Vector3)flashed.GetShaderParameter("offset")!;
            ok &= Mathf.IsEqualApprox(row.X, (1f - 100f / 255f) * 0.5f);
            ok &= Mathf.IsEqualApprox(offset.X, 100f + 128f * (1f - 100f / 255f));
            GD.Print($"[colorcheck] 闪白：行 {row.X:F3}，偏移 {offset.X:F1}");
        }
        else ok = false;

        node.QueueFree();
        GD.Print($"[colorcheck] 增益着色可用={ok}");
        QuitGame(ok ? 0 : 1);
    }

    private void RunWardrobeCheck()
    {
        var ok = true;
        if (_outfits is null || _heroBase is null || _bag is null)
        {
            GD.Print("[wardrobecheck] 换装合成器还没准备好");
            QuitGame(1);
            return;
        }

        var equipment = _bag.EquipmentItems(_bag.EquipmentFor(PlayerCombatId));
        var outfit = _outfits.Prepare(_heroBase, equipment, _classId, _heroBase.Id);
        var composed = outfit.Actor.Clips.Count(clip =>
            clip.Value.Layers.Length == 1 && clip.Value.Layers[0].File.Length == 0);
        GD.Print($"[wardrobecheck] 装备 {string.Join(",", equipment.Select(pair => $"{pair.Key}={pair.Value}"))}，" +
                 $"合成片段 {composed} 段，合成贴图 {outfit.TextureKeys.Count} 张");
        ok &= composed > 0;

        if (outfit.Actor.Clips.GetValueOrDefault("idle-south") is { } idle)
        {
            if (Inotia4.Rendering.ComposedTextures.Find(idle.Layers[0].Key) is { } texture)
            {
                var directory = ProjectSettings.GlobalizePath("res://.shots");
                DirAccess.MakeDirRecursiveAbsolute(directory);
                var path = System.IO.Path.Combine(directory, "wardrobe-idle-south.png");
                var image = texture.GetImage();
                image.SavePng(path);

                var pixels = image.GetData();
                var greenEdge = 0;
                var softEdge = 0;
                for (var index = 0; index < pixels.Length; index += 4)
                {
                    var alpha = pixels[index + 3];
                    if (alpha is 0 or 255) continue;
                    softEdge += 1;
                    if (pixels[index + 1] >= 110 && pixels[index] <= 70 && pixels[index + 2] <= 70) greenEdge += 1;
                }

                // 像素画不能有一层平滑：原版开着 pixelArt（纹理过滤 NEAREST），合成也按最近邻取样。
                // 之前按双线性取样时，整数坐标正好落在两格中间，整张人物被糊成 50/50 混色
                // （待机片带约 3400 个半透明像素，原始素材是 0 个）。这一条守住那个回归。
                var softBudget = pixels.Length / 4 / 200;   // 0.5% 以内算素材自带的软边
                ok &= softEdge <= softBudget;
                ok &= greenEdge == 0;
                GD.Print($"[wardrobecheck] 待机片带：{idle.FrameWidth}×{idle.FrameHeight}，{idle.Frames} 帧，" +
                         $"锚点 {idle.OriginX:F3},{idle.OriginY:F3}，帧率 {idle.FrameRate:F2}，" +
                         $"软边 {softEdge} 像素（上限 {softBudget}），边缘渗绿 {greenEdge} 像素 → {path}");
            }
            else
            {
                GD.Print("[wardrobecheck] 合成贴图不在登记表里");
                ok = false;
            }
        }
        else
        {
            GD.Print("[wardrobecheck] 合成外观里没有 idle-south");
            ok = false;
        }

        if (_player?.Definition.Clips.GetValueOrDefault("idle-south") is { } playerIdle)
        {
            var composedClip = playerIdle.Layers.Length == 1 && playerIdle.Layers[0].File.Length == 0;
            var drawn = _player.Visual.HasArtwork;
            ok &= composedClip && drawn;
            GD.Print($"[wardrobecheck] 主角外观：合成片段={composedClip}，画面已画出={drawn}，" +
                     $"当前动作 {_player.Visual.Animation}");
        }
        else
        {
            GD.Print("[wardrobecheck] 主角身上没有 idle-south");
            ok = false;
        }

        GD.Print($"[wardrobecheck] 换装外观可用={ok}");
        QuitGame(ok ? 0 : 1);
    }

    private void RunStageOutfitCheck()
    {
        var ok = true;
        if (_party is null || _stage is null)
        {
            GD.Print("[stageoutfit] 队伍还没准备好");
            QuitGame(1);
            return;
        }

        var member = _party.JoinStory("mercenary-olaf");
        var memberId = member.Id;

        _stage.ShowStageMap("shadow-camp", _position, "south");
        using var cast = JsonDocument.Parse($$"""
        {"cast":[{"id":"story-olaf-d48a31ff","actor":"story-olaf-d48a31ff","memberId":"{{memberId}}"}]}
        """);
        _stage.SetCast(cast.RootElement);

        var actor = _stage.AppearActor("story-olaf-d48a31ff", new Vec2(_position.X + 64f, _position.Y), "south");
        if (actor is null)
        {
            GD.Print("[stageoutfit] 舞台演员没建出来");
            QuitGame(1);
            return;
        }

        var definition = actor.Definition;
        var composed = definition.Clips.Values.Count(clip =>
            clip.Layers.Length == 1 && clip.Layers[0].File.Length == 0);
        var registered = definition.Clips.Values
            .Where(clip => clip.Layers.Length == 1 && clip.Layers[0].File.Length == 0)
            .All(clip => Inotia4.Rendering.ComposedTextures.Find(clip.Layers[0].Key) is not null);

        ok &= composed > 0;
        ok &= registered;

        GD.Print($"[stageoutfit] 队员 {memberId}（职业 {member.ClassId}）：" +
                 $"舞台片段 {definition.Clips.Count} 段，其中合成 {composed} 段，贴图已登记={registered}");

        var baseActor = _loader.World.Actors.GetValueOrDefault(member.Definition.Actor);
        ok &= baseActor is not null && baseActor.Clips["idle-south"].Layers[0].File.Length > 0;

        GD.Print($"[stageoutfit] 剧情舞台队员换装可用={ok}");
        QuitGame(ok ? 0 : 1);
    }

    private void RunWorldObjectCheck()
    {
        var ok = true;
        if (_stage is null)
        {
            GD.Print("[objectcheck] 舞台还没准备好");
            QuitGame(1);
            return;
        }

        _stage.ShowStageMap("shadow-camp", _position, "south");

        var actor = "transparent-boulder-ba4cb42f";
        var places = new List<string>();
        for (var index = 0; index < 3; index++)
        {
            var payload = "{\"kind\":\"place\",\"scope\":\"visit\",\"entity\":{" +
                          $"\"id\":\"story-object-test-{index}\",\"actor\":\"{actor}\"," +
                          $"\"map\":\"shadow-camp\",\"x\":{16 + index * 24},\"y\":64,\"visible\":true}}}}";
            using var command = JsonDocument.Parse(payload);
            _stage.ApplyWorldObject(command.RootElement, "story-boulder-test");
            places.Add($"story-object-test-{index}");
        }

        var instances = places
            .Select(id => _stage.ActorFor(StoryStage.EntityKey(id)))
            .Where(actorNode => actorNode is not null)
            .ToArray();
        ok &= instances.Length == 3;
        ok &= instances.Distinct().Count() == 3;

        var positions = instances.Select(node => node!.Position).ToArray();
        ok &= positions.Distinct().Count() == 3;

        var bound = _stage.ActorForAlias("story-boulder-test");
        ok &= bound is not null && ReferenceEquals(bound, instances[2]);

        var inWorld = _session.StoryWorld.Entity("story-object-test-0") is not null;
        ok &= !inWorld;

        GD.Print($"[objectcheck] 三个物件实例 {instances.Length} 个（互不相同 {instances.Distinct().Count()}），" +
                 $"位置 {string.Join(" / ", positions.Select(p => $"({p.X:F0},{p.Y:F0})"))}，" +
                 $"别名指向第 {(bound is null ? "无" : (instances.ToList().IndexOf(bound!) + 1).ToString())} 个实例，" +
                 $"写进正式世界={inWorld}");

        GD.Print($"[objectcheck] world-object 可用={ok}");
        QuitGame(ok ? 0 : 1);
    }

    private static int BlendTier(string blend) => blend switch
    {
        "add" => 1,
        "multiply" => 2,
        "screen" => 3,
        _ => 0,
    };

    private static int MaterialTier(AnimatedSprite2D layer) => layer.Material switch
    {
        CanvasItemMaterial material when material.BlendMode == CanvasItemMaterial.BlendModeEnum.Add => 1,
        CanvasItemMaterial material when material.BlendMode == CanvasItemMaterial.BlendModeEnum.Mul => 2,
        _ when ScreenBlend.IsScreen(layer.Material) => 3,
        _ => 0,
    };

    private sealed class FixedReactionPorts : ISkillReactionPorts
    {
        public double Random() => 0.0;

        public SkillReactionBuff? LearnedBuff(string ownerId, string skill) =>
            new(skill, 1, new BattleBuffEffect { DurationMs = 6000, TickMs = 0 });
    }
}
