namespace Inotia4.Domain.Tests;

using static TestData;

internal static class AudioAndEffectsTests
{
    public static void Register(Harness run)
    {
        run.Case("音频：目录按真实 audio.json 解析，武器与怪物反馈表齐备", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var catalog = JsonSerializer.Deserialize<AudioCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "audio.json")))!;

            run.Equal(3, catalog.Version, "目录版本");
            run.Equal("BGM09", catalog.MenuMusic, "菜单音乐");
            run.Equal(13, catalog.Music.Count, "十三首 BGM");
            run.Equal(170, catalog.Effects.Count, "一百七十条音效");
            run.Equal(54, catalog.Skills.Count, "五十四门技能音效");

            foreach (var (id, path) in catalog.Music)
                run.True(path.Length > 0, $"{id} 的 BGM 路径为空");
            foreach (var (map, entry) in catalog.Maps)
            {
                if (entry.Music is { Length: > 0 } music)
                    run.True(catalog.Music.ContainsKey(music), $"{map} 引用了不存在的 BGM {music}");
                if (entry.Ambience is { Length: > 0 } ambience)
                    run.True(catalog.Effects.ContainsKey(ambience), $"{map} 引用了不存在的环境音 {ambience}");
            }

            run.Equal(10, catalog.Combat.Weapons.Count, "十种武器的反馈表");
            run.True(catalog.Combat.Weapons["unarmed"].Miss is null, "徒手没有落空声");
            run.True(catalog.Combat.Weapons["longsword"].Normal.Length == 2, "长剑两种普通命中音");
            run.Equal(8, catalog.Combat.Weapons["longsword"].Normal[0].Weight, "长剑主音权重 8");
            run.Equal(2, catalog.Combat.Weapons["longsword"].Normal[1].Weight, "长剑副音权重 2");

            foreach (var key in new[] { "open", "move", "select", "questStart", "questComplete",
                         "heal", "loot", "itemMove", "chestOpen", "enchant", "craft" })
                run.True(catalog.Ui.Of(key).Length > 0, $"界面音效 {key} 为空");
            run.Equal("UI_Menu_select", catalog.Ui.Of("select"), "选中音");
            run.Equal(string.Empty, catalog.Ui.Of("不存在的键"), "未知键返回空串");
        });

        run.Case("音频：命中反馈按固定次序选音（落空→敌人受击→暴击→格挡→加权普通）", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var catalog = JsonSerializer.Deserialize<AudioCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "audio.json")))!;

            run.Equal("Weapon_Sword_Miss", AudioCueRules.PlayerHit(catalog, "longsword", "miss", null, () => 0));
            run.True(AudioCueRules.PlayerHit(catalog, "unarmed", "miss", null, () => 0) is null, "徒手落空没有声音");

            var struckEnemy = catalog.Enemies.First(pair => pair.Value.Struck is { Length: > 0 });
            run.Equal(struckEnemy.Value.Struck,
                AudioCueRules.PlayerHit(catalog, "longsword", "critical", struckEnemy.Key, () => 0),
                "敌人受击声优先于暴击声");

            run.Equal("Weapon_Sword_Critical",
                AudioCueRules.PlayerHit(catalog, "longsword", "critical", null, () => 0), "暴击声");
            run.Equal("Weapon_Punch",
                AudioCueRules.PlayerHit(catalog, "longsword", "shield-block", null, () => 0), "盾挡算被格挡");
            run.Equal("Weapon_Punch",
                AudioCueRules.PlayerHit(catalog, "longsword", "weapon-block", null, () => 0), "武器格挡同理");

            run.Equal("Weapon_Sword_Attack",
                AudioCueRules.PlayerHit(catalog, "longsword", "hit", null, () => 0.79), "低随机值取主音");
            run.Equal("Weapon_Sword_Attack_voice",
                AudioCueRules.PlayerHit(catalog, "longsword", "hit", null, () => 0.80), "高随机值取副音");

            run.Equal("Weapon_Punch",
                AudioCueRules.PlayerHit(catalog, "unknown-kind", "hit", null, () => 0), "未知武器退回徒手");

            run.Throws(() => AudioCueRules.PlayerHit(catalog, "longsword", "hit", null, () => 1), "音频随机值无效");
        });

        run.Case("音频：战斗预加载清单覆盖升级、盾挡、全部武器与敌人反馈", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var catalog = JsonSerializer.Deserialize<AudioCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "audio.json")))!;

            var names = AudioCueRules.PrepareCombatNames(catalog, ["dark-strike", null], ["extra-sound"]);
            var set = names.Where(name => !string.IsNullOrEmpty(name)).ToHashSet();

            run.True(set.Contains(AudioCueRules.LevelUpEffect), "升级音在清单里");
            run.True(set.Contains(catalog.Combat.ShieldBlock), "盾挡音在清单里");
            run.True(set.Contains(catalog.Combat.PeriodicDamage), "持续伤害音在清单里");
            run.True(set.Contains("Weapon_Sword_Attack"), "武器普通命中音在清单里");
            run.True(set.Contains("Weapon_Sword_Miss"), "武器落空音在清单里");
            run.True(set.Contains(catalog.Skills["dark-strike"]), "技能音在清单里");
            run.True(set.Contains("extra-sound"), "动作自带音在清单里");

            var enemy = catalog.Enemies.Values.First(entry => entry.Attack is { Length: > 0 });
            run.True(set.Contains(enemy.Attack!), "敌人出手音在清单里");

            run.Equal(11, AudioCueRules.PrepareUiNames(catalog).Count(name => !string.IsNullOrEmpty(name)),
                "界面音效十一条");
        });

        run.Case("音频：两个开关的读写口径，只有显式 false 才算关", () =>
        {
            var store = new Dictionary<string, string>();
            var settings = new AudioSettings(key => store.GetValueOrDefault(key), (key, value) => store[key] = value);

            run.True(settings.Music, "默认开音乐");
            run.True(settings.Effects, "默认开音效");

            run.True(!settings.SetEnabled("music", true), "重复设置不算改动");
            run.True(!store.ContainsKey(AudioSettings.StorageKey), "没有改动就不落盘");

            run.True(settings.SetEnabled("effects", false), "关音效");
            run.True(!settings.Effects);
            run.True(store.ContainsKey(AudioSettings.StorageKey), "改动后落盘");

            var reloaded = new AudioSettings(key => store.GetValueOrDefault(key), (key, value) => store[key] = value);
            run.True(reloaded.Music, "音乐仍是开");
            run.True(!reloaded.Effects, "音效仍是关");

            store[AudioSettings.StorageKey] = "{}";
            var empty = new AudioSettings(key => store.GetValueOrDefault(key), (key, value) => store[key] = value);
            run.True(empty.Music && empty.Effects, "缺字段按开");

            store[AudioSettings.StorageKey] = "not json";
            var broken = new AudioSettings(key => store.GetValueOrDefault(key), (key, value) => store[key] = value);
            run.True(broken.Music && broken.Effects, "坏 JSON 按开");

            run.Throws(() => settings.SetEnabled("不存在的通道", true), "未知的音频通道");
        });

        run.Case("特效：真实 world.json 的 19 个剧情特效都能解析，且每层都画得出来", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var world = JsonSerializer.Deserialize<WorldIndex>(
                File.ReadAllText(Path.Combine(root, "content", "world.json")))!;

            run.Equal(19, world.StoryEffects.Count, "十九个剧情特效");

            var problems = EffectColors.Problems(world.StoryEffects);
            run.Equal(0, problems.Count, $"特效绘制问题：{string.Join("；", problems.Take(5))}");

            var clips = 0;
            var layers = 0;
            foreach (var (id, entry) in world.StoryEffects)
            {
                run.True(entry.Clips.Count > 0, $"{id} 没有片段");

                var clip = entry.Clip();
                run.True(clip is not null, $"{id} 取不到片段");

                run.True(entry.Placement is null or "ground" or "above-characters",
                    $"{id} 的层位不认识：{entry.Placement}");

                foreach (var (name, value) in entry.Clips)
                {
                    clips++;
                    run.Equal(EffectColors.FormatVersion, value.Version, $"{id}/{name} 的契约版本");
                    run.True(value.Frames > 0, $"{id}/{name} 没有帧");
                    run.True(value.FrameWidth > 0 && value.FrameHeight > 0, $"{id}/{name} 帧尺寸无效");
                    run.True(value.FrameRate > 0, $"{id}/{name} 帧率无效");

                    foreach (var layer in value.Layers)
                    {
                        layers++;
                        run.True(layer.File.Length > 0, $"{id}/{name} 的层没有素材路径");
                        // 每层都要能算出绘制方式；backdrop 层必须带运算链。
                        var draw = EffectColors.LayerDrawOf(layer);
                        if (draw.IsBackdrop) run.True(draw.Operations.Length > 0, $"{id}/{name} 的 backdrop 层没有运算");
                    }
                }
            }

            Console.WriteLine($"      覆盖 {world.StoryEffects.Count} 个特效、{clips} 个片段、{layers} 层");
        });

        run.Case("特效：层绘制方式的判断对得上特效配色基准", () =>
        {
            EffectClip Clip(int version, params EffectLayer[] layers) => new()
            {
                Version = version, Frames = 1, FrameWidth = 1, FrameHeight = 1, FrameRate = 1, Layers = layers,
            };

            foreach (var blend in EffectColors.DirectBlends)
            {
                var layer = new EffectLayer { Key = "k", File = "f.png", Blend = blend };
                run.Null(EffectColors.LayerProblem(Clip(1, layer), layer), $"{blend} 应当可画");
                var draw = EffectColors.LayerDrawOf(layer);
                run.True(!draw.IsBackdrop, $"{blend} 不是 backdrop");
                run.Equal(blend, draw.Blend, $"{blend} 原样带回");
            }

            var backdrop = new EffectLayer
            {
                Key = "k", File = "f.png", Blend = EffectBlends.Backdrop, Operations = ["multiply", "add"],
            };
            var backdropDraw = EffectColors.LayerDrawOf(backdrop);
            run.True(backdropDraw.IsBackdrop, "backdrop 层");
            run.Equal("multiply,add", string.Join(",", backdropDraw.Operations), "运算链原样带回");
            run.Null(EffectColors.LayerProblem(Clip(1, backdrop), backdrop), "带运算的 backdrop 可画");

            var empty = new EffectLayer { Key = "k", File = "f.png", Blend = EffectBlends.Backdrop };
            run.Throws(() => EffectColors.LayerDrawOf(empty), "backdrop 层没有可作用的运算");
            run.True(EffectColors.LayerProblem(Clip(1, empty), empty) is not null, "空运算链被判为问题");

            run.True(EffectColors.LayerProblem(Clip(2, backdrop), backdrop)?.Contains("契约版本") == true, "版本不符");
            var unknownOp = new EffectLayer { Key = "k", File = "f.png", Blend = EffectBlends.Add, Operations = ["voodoo"] };
            run.True(EffectColors.LayerProblem(Clip(1, unknownOp), unknownOp)?.Contains("颜色运算") == true, "未知运算");
            var unknownBlend = new EffectLayer { Key = "k", File = "f.png", Blend = "hologram" };
            run.True(EffectColors.LayerProblem(Clip(1, unknownBlend), unknownBlend)?.Contains("绘制方式") == true, "未知绘制方式");

            // backdrop 没有背景合成路径时的近似：有 multiply 就用正片叠底，否则相加。
            run.Equal(EffectBlends.Multiply, EffectColors.BackdropApproximation(["multiply"]), "有乘法就按正片叠底");
            run.Equal(EffectBlends.Add, EffectColors.BackdropApproximation(["color-dodge"]), "其余按相加");
        });

        run.Case("特效：角色定义解析出特效与头顶锚点", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var world = JsonSerializer.Deserialize<WorldIndex>(
                File.ReadAllText(Path.Combine(root, "content", "world.json")))!;

            run.True(world.Actors.TryGetValue("kiyan", out var hero), "world.json 里有主角 kiyan");
            run.Equal(0f, hero!.EffectAnchor?.X, "特效锚点 x");
            run.Equal(-4f, hero.EffectAnchor?.Y, "特效锚点 y");
            run.Equal(-22f, hero.HeadAnchor?.Y, "头顶锚点 y");

            // 锚点缺省时按 (0,0)：没有这两个字段的角色不该被塞进默认碰撞盒的值。
            var bare = world.Actors.Values.First(actor => actor.EffectAnchor is null);
            run.True(bare.EffectAnchor is null, $"{bare.Id} 没有特效锚点");
        });

        run.Case("派发：普攻按挥击帧与命中帧派发，after-strike 的挥击排在接触之后", () =>
        {
            var port = new RecordingActionPort();
            var dispatcher = new CombatActionDispatcher(port);

            var caster = new Combatant("player", "ally", new Vec2(100, 100), new CollisionBox());
            var target = new Combatant("enemy-1", "enemy", new Vec2(120, 100), new CollisionBox());
            port.Actors["player"] = caster;
            port.Actors["enemy-1"] = target;

            ResolvedBasicAttack Attack(string swingOrder, int swingFrame, int strikeFrame) =>
                BasicAttackRules.Resolve(
                    new Dictionary<string, BasicAttackDefinition>
                    {
                        ["test"] = new()
                        {
                            CycleFrames = 10,
                            StrikeFrame = strikeFrame,
                            SwingFrame = swingFrame,
                            SwingOrder = swingOrder,
                            Swings = ["slash-effect"],
                            FrameDurationMs = 60,
                        },
                    },
                    new ActorDefinition
                    {
                        Id = "hero",
                        Clips = new Dictionary<string, ActorClip>
                        {
                            ["attack-south"] = new() { Frames = 10, FrameWidth = 1, FrameHeight = 1, FrameRate = 1 },
                            ["attack-north"] = new() { Frames = 10, FrameWidth = 1, FrameHeight = 1, FrameRate = 1 },
                            ["attack-east"] = new() { Frames = 10, FrameWidth = 1, FrameHeight = 1, FrameRate = 1 },
                            ["attack-west"] = new() { Frames = 10, FrameWidth = 1, FrameHeight = 1, FrameRate = 1 },
                        },
                    },
                    new BasicAttackBinding
                    {
                        ProfileId = "test",
                        Clips = new Dictionary<string, string>
                        {
                            ["south"] = "attack-south",
                            ["north"] = "attack-north",
                            ["east"] = "attack-east",
                            ["west"] = "attack-west",
                        },
                    });

            CombatAction Action(ResolvedBasicAttack attack) => new()
            {
                Caster = caster,
                Target = target,
                Facing = "south",
                BasicAttack = attack,
            };

            var plain = Attack("", 2, 5);
            dispatcher.Frame(Action(plain), 2, (id, hand) => port.Contact(id, hand));
            run.True(port.Effects.Contains("slash-effect"), "挥击帧放挥击特效");
            run.Equal(caster.Position, port.EffectPosition, "挥击从出手者脚点绘制");
            run.Equal(0, port.Contacts.Count, "挥击帧不结算接触");

            port.Reset();
            dispatcher.Frame(Action(plain), 5, (id, hand) => port.Contact(id, hand));
            run.Equal("contact:enemy-1:main-hand", port.Contacts.FirstOrDefault(), "命中帧结算接触");

            port.Reset();
            var late = Attack("after-strike", 5, 5);
            dispatcher.Frame(Action(late), 5, (id, hand) => port.Log.Add($"contact:{id}:{hand}"));
            var contactIndex = port.Log.ToList().IndexOf("contact:enemy-1:main-hand");
            var swingIndex = port.Log.ToList().IndexOf("effect:slash-effect");
            run.True(contactIndex >= 0, "命中帧结算了接触");
            run.True(swingIndex > contactIndex, $"挥击排在接触之后（实际 contact={contactIndex}、swing={swingIndex}）");

            port.Reset();
            dispatcher.Frame(Action(plain), 0, (_, _) => port.Log.Add("contact"));
            run.Equal(0, port.Contacts.Count, "普通帧不结算");
            run.Equal(0, port.Effects.Count, "普通帧不放特效");
            run.Equal(1, port.Poses.Count, "每帧都推动作");
        });

        run.Case("派发：投射物普攻走飞行，抵达后才结算接触", () =>
        {
            var port = new RecordingActionPort();
            var dispatcher = new CombatActionDispatcher(port);
            var caster = new Combatant("player", "ally", new Vec2(100, 100), new CollisionBox());
            var target = new Combatant("enemy-1", "enemy", new Vec2(200, 100), new CollisionBox());
            port.Actors["player"] = caster;
            port.Actors["enemy-1"] = target;

            var attack = BasicAttackRules.Resolve(
                new Dictionary<string, BasicAttackDefinition>
                {
                    ["bow"] = new()
                    {
                        CycleFrames = 8, StrikeFrame = 3, SwingFrame = 2, Swings = ["shoot"],
                        Projectile = new BasicAttackProjectile { Effect = "arrow", StepDistancePx = 16, StepDurationMs = 60 },
                        FrameDurationMs = 60,
                    },
                },
                new ActorDefinition
                {
                    Id = "archer",
                    Clips = new Dictionary<string, ActorClip>
                    {
                        ["attack-south"] = new() { Frames = 8, FrameWidth = 1, FrameHeight = 1, FrameRate = 1 },
                        ["attack-north"] = new() { Frames = 8, FrameWidth = 1, FrameHeight = 1, FrameRate = 1 },
                        ["attack-east"] = new() { Frames = 8, FrameWidth = 1, FrameHeight = 1, FrameRate = 1 },
                        ["attack-west"] = new() { Frames = 8, FrameWidth = 1, FrameHeight = 1, FrameRate = 1 },
                    },
                },
                new BasicAttackBinding
                {
                    ProfileId = "bow",
                    Clips = new Dictionary<string, string>
                    {
                        ["south"] = "attack-south",
                        ["north"] = "attack-north",
                        ["east"] = "attack-east",
                        ["west"] = "attack-west",
                    },
                });

            var action = new CombatAction { Caster = caster, Target = target, Facing = "south", BasicAttack = attack };
            dispatcher.Frame(action, 3, (id, hand) => port.Contact(id, hand));

            run.Equal(0, port.Contacts.Count, "抵达前不结算接触");

            // 把运行时推到飞行结束：飞行事件由 runtime 在推步时发出，抵达回调才结算。
            // runtime 要求逐帧推进（每次 +1）；每段飞行排一个「下一步」的活，所以要多给几帧。
            for (var frame = 1; frame <= 60; frame++)
            {
                port.Frame = frame;
                port.Runtime.Step(frame);
            }

            run.True(port.Flights.Count > 0, "飞行过程中发出了进度事件");
            run.Equal("contact:enemy-1:main-hand", port.Contacts.FirstOrDefault(), "飞行抵达后结算接触");
        });

        run.Case("命中反馈：可见性、数字分组与冲击判定", () =>
        {
            var hit = new CombatHitFeedback(new HitResult(HitKind.Hit, 42), "weapon",
                Periodic: false, CasterControlled: true, TargetFriendly: false, TargetParty: false,
                InvolvesControlled: true);
            var plan = CombatFeedback.Plan(hit);
            run.True(plan.Digits, "真掉血要出数字");
            run.Equal("enemy", plan.DigitStyle);
            run.Equal("normal", plan.Impact);
            run.True(plan.Flash, "掉血要闪");
            run.False(plan.Shake, "非暴击不震屏");

            var miss = hit with { Hit = new HitResult(HitKind.Miss, 0) };
            var missPlan = CombatFeedback.Plan(miss);
            run.True(missPlan.Digits);
            run.Equal("miss", missPlan.DigitStyle);
            run.Equal("miss", missPlan.Impact);
            run.False(missPlan.Flash, "落空不闪");

            var block = hit with { Hit = new HitResult(HitKind.ShieldBlock, 0) };
            var blockPlan = CombatFeedback.Plan(block);
            run.Equal(null, blockPlan.Impact, "格挡不放冲击");
            run.False(blockPlan.Digits, "零伤害不出数字");

            var critical = hit with { Hit = new HitResult(HitKind.Critical, 90) };
            var criticalPlan = CombatFeedback.Plan(critical);
            run.Equal("critical", criticalPlan.Impact);
            run.True(criticalPlan.Shake, "主角出手的暴击要震屏");
            run.Equal("enemyCritical", criticalPlan.DigitStyle, "暴击数字走敌方暴击组");

            var npcCritical = critical with { CasterControlled = false, InvolvesControlled = false, TargetParty = false };
            run.Equal(null, CombatFeedback.Plan(npcCritical).Impact, "看不到的那一下不放暴击冲击");

            var partyHit = new CombatHitFeedback(new HitResult(HitKind.Critical, 30), "weapon",
                Periodic: false, CasterControlled: false, TargetFriendly: true, TargetParty: true,
                InvolvesControlled: false);
            var partyPlan = CombatFeedback.Plan(partyHit);
            run.Equal("partyCritical", partyPlan.DigitStyle);
            run.True(partyPlan.Digits, "我方挨打要出数字");

            var periodic = critical with { Periodic = true };
            var periodicPlan = CombatFeedback.Plan(periodic);
            run.True(periodicPlan.Digits);
            run.Equal(null, periodicPlan.Impact, "持续伤害不放冲击");
            run.False(periodicPlan.Shake, "持续伤害不震屏");
        });

        run.Case("切换操控后暴击数字认上阵队员和当前操控者的召唤物，只有本人出手才震屏", () =>
        {
            string? Owner(string id) => id switch { "wolf" => "ally", "bat" => "hero", _ => null };
            FeedbackPlan Critical(string caster, string target, bool enabled = true)
            {
                var feedback = CombatFeedback.ForActors(new HitResult(HitKind.Critical, 10), "weapon", false,
                    caster, target, "ally", target != "enemy", ["hero", "ally"], Owner);
                return CombatFeedback.Plan(feedback, enabled);
            }

            run.True(Critical("ally", "enemy").Shake);
            run.False(Critical("hero", "enemy").Digits);
            run.False(Critical("bat", "enemy").Digits);
            var summon = Critical("wolf", "enemy");
            run.True(summon.Digits);
            run.Equal("critical", summon.Impact);
            run.False(summon.Shake);
            var member = Critical("enemy", "hero");
            run.True(member.Digits);
            run.Equal("partyCritical", member.DigitStyle);
            run.Equal(null, member.Impact);
            run.Equal("critical", Critical("enemy", "ally").Impact);
            run.Equal("partyCritical", Critical("enemy", "wolf").DigitStyle);
            run.True(Critical("enemy", "wolf").Digits);
            run.False(Critical("enemy", "bat").Digits);
            var disabled = Critical("ally", "enemy", false);
            run.True(disabled.Digits);
            run.Equal("enemyCritical", disabled.DigitStyle);
            run.Equal("normal", disabled.Impact);
            run.False(disabled.Shake);
        });

        run.Case("命中反馈：素材选择按固定次序，关掉装饰也先抽一次爆闪", () =>
        {
            var definition = new CombatFeedbackDefinition
            {
                Digits = new CombatDamageDigits
                {
                    Enemy = ["digit-enemy"],
                    EnemyCritical = ["digit-enemy-critical"],
                    Miss = ["digit-miss"],
                },
                NormalImpacts = ["impact-a", "impact-b"],
                SkillImpact = "impact-skill",
                CriticalImpact = "impact-critical",
                CriticalRing = "ring",
                CriticalBursts = ["burst", "rays"],
                MissEffect = "miss-ripple",
            };

            var critical = new CombatHitFeedback(new HitResult(HitKind.Critical, 10), "weapon",
                Periodic: false, CasterControlled: true, TargetFriendly: false, TargetParty: false,
                InvolvesControlled: true);

            var decorated = CombatFeedback.Select(critical, definition, () => 0.0);
            run.Equal(3, decorated.Impacts.Count, "暴击三处素材");
            run.Equal("impact-critical", decorated.Impacts[0].Name);
            run.True(decorated.Impacts[0].Attached, "冲击跟着受击者");
            run.Equal("ring", decorated.Impacts[1].Name);
            run.Equal("burst", decorated.Impacts[2].Name);
            run.False(decorated.Impacts[2].Attached, "爆闪不跟随");
            run.Equal("digit-enemy-critical", decorated.DigitEffect, "暴击数字走敌方暴击组");

            // 关掉装饰：只剩冲击，但随机数仍被抽一次（否则同种子后续序列会变）。
            var calls = 0;
            Func<double> Counting() => () =>
            {
                calls += 1;
                return 0.0;
            };

            calls = 0;
            var plainDecorated = CombatFeedback.Select(critical, definition, Counting());
            var withDecorations = calls;
            calls = 0;
            var plainBare = CombatFeedback.Select(critical, definition, Counting(), criticalDecorations: false);
            run.Equal(1, plainBare.Impacts.Count, "关掉装饰只剩冲击");
            run.Equal("impact-a", plainBare.Impacts[0].Name, "关闭暴击光效后回到普通冲击");
            run.Equal(withDecorations, calls, "关掉装饰时随机消耗次数不变");
            run.Equal(1, calls, "回到普通冲击时复用爆闪的随机数");

            var normal = critical with { Hit = new HitResult(HitKind.Hit, 10) };
            var picked = CombatFeedback.Select(normal, definition, () => 0.99);
            run.Equal("impact-b", picked.Impacts[0].Name, "0.99 抽到池子最后一个");
            run.Equal("digit-enemy", picked.DigitEffect);

            var skill = normal with { Style = "skill" };
            run.Equal("impact-skill", CombatFeedback.Select(skill, definition, () => 0.0).Impacts[0].Name);

            var miss = normal with { Hit = new HitResult(HitKind.Miss, 0) };
            var missed = CombatFeedback.Select(miss, definition, () => 0.0);
            run.Equal("miss-ripple", missed.Impacts[0].Name);
            run.Equal("digit-miss", missed.DigitEffect);

            run.Equal(11, definition.AllEffects().Count, "素材清单条数");
        });

        run.Case("命中反馈：数字逐位摆放、第 4 帧按停留帧数重复、池满挑进度最大的", () =>
        {
            var digits = CombatFeedback.DamageDigits(1234);
            run.Equal(4, digits.Count);
            run.Equal(1, digits[0].Digit);
            run.Equal(-16f, digits[0].X, "四位数字从 -16 起铺开");
            run.Equal(8f, digits[3].X);
            run.Equal(0f, digits[0].Y);
            run.Equal(2f, digits[1].Y, "偶数位错开两像素");
            run.Equal(180, digits[3].DelayMs, "每位延后 60 毫秒");
            run.Equal(0, digits[3].HoldFrames, "最后一位停得最短");

            var miss = CombatFeedback.DamageDigits(0, miss: true);
            run.Equal(1, miss.Count);
            run.Equal(10, miss[0].Digit, "落空画素材 10");
            run.Equal(0f, miss[0].X);
            run.Equal(0f, miss[0].Y);

            var sequence = CombatFeedback.DigitSequence(6, 3);
            run.Equal(9, sequence.Count, "6 帧 + 第 4 帧多重复 3 次");
            run.Equal(4, sequence[4]);
            run.Equal(4, sequence[7], "第 4 帧重复到第 7 项");
            run.Equal(5, sequence[8]);

            run.Equal(-1, CombatFeedback.ReusableDigit([0, 0, 0]), "都没推进时不能复用");
            run.Equal(1, CombatFeedback.ReusableDigit([1, 3, 2]), "挑进度最大的");
            run.Equal(2, CombatFeedback.ReusableDigit([0, 1, 2]));
        });

        run.Case("世界物件：objective 从剧本 place 命令进世界状态，并参与商人判定", () =>
        {
            static JsonElement Parse(string json) => JsonDocument.Parse(json).RootElement;

            var world = new StoryWorldState();
            var sink = new WorldStateSink(world);
            var skipped = new List<string>();

            WorldCommands.Apply(Parse("""
                {"type":"world","command":{"kind":"place","scope":"visit","entity":{
                  "id":"story-object-1","map":"shadow-camp","actor":"story-boulder","x":100,"y":200,
                  "objective":"quest-target-1","hint":"一块巨石"}}}
            """), sink, skipped);
            run.Equal(0, skipped.Count, "place 命令被接受");

            var entity = world.Entity("story-object-1") ?? throw new Exception("物件没进世界状态");
            run.Equal("quest-target-1", entity.Objective, "objective 进了世界状态");
            run.Equal("一块巨石", entity.Hint, "hint 也进了世界状态");

            WorldCommands.Apply(Parse("""
                {"type":"world","command":{"kind":"place","entity":{
                  "id":"story-object-2","map":"shadow-camp","actor":"merchant","x":0,"y":0}}}
            """), sink, skipped);
            run.Null(world.Entity("story-object-2")?.Objective, "没写 objective 就是 null");
        });

        run.Case("稳定种子：同一身份串永远得出同一个值", () =>
        {
            run.Equal(2543096389u, StableSeed.Of("summon-1"));
            run.Equal(3309214433u, StableSeed.Of("player"));
            run.Equal(524579133u, StableSeed.Of("enemy-beast-companion-1"));
        });
    }
}
