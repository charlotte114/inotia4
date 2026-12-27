namespace Inotia4.Domain.Tests;

using static TestData;

internal static class PresentationTests
{
    public static void Register(Harness run)
    {
        run.Case("技能音效取舍：自带音效的事件不再叠一次", () =>
        {
            SkillAction Action(params SkillEvent[] events) => new()
            {
                CooldownFrames = 0,
                ApproachDistanceUnits = 0,
                SearchRadiusPx = 0,
                Events = [.. events],
            };

            ActionDispatchDefinition Dispatch() => new() { BreaksStealth = false };

            run.False(SkillSoundRules.PlaysOwnSound(Action()), "没有事件时由技能音效出声");
            run.False(SkillSoundRules.PlaysOwnSound(Action(new FeedbackEvent { Frame = 5 })),
                "feedback 不带 sound 不挡技能音效");
            run.True(SkillSoundRules.PlaysOwnSound(Action(new FeedbackEvent { Frame = 5, Sound = "hit" })),
                "feedback 带 sound 自带出声");
            run.True(SkillSoundRules.PlaysOwnSound(Action(new UnitsEvent { Frame = 3, Dispatch = Dispatch() })),
                "units 带 dispatch 自带出声");
            run.True(SkillSoundRules.PlaysOwnSound(Action(new SummonEvent
            {
                Frame = 3, Dispatch = Dispatch(), Effect = string.Empty,
                Placement = new SummonPlacement
                {
                    SearchGapPx = 8, SearchExtentPx = 8, JitterPx = 0,
                },
            })), "summon 带 dispatch 自带出声");
            run.False(SkillSoundRules.PlaysOwnSound(Action(new UnitsEvent { Frame = 3 })),
                "units 没有 dispatch 不挡技能音效");
            run.True(SkillSoundRules.PlaysOwnSound(Action(new UnitsEvent
            {
                Frame = 3, Dispatch = new ActionDispatchDefinition { BreaksStealth = false, Sound = null },
            })), "dispatch 没写 sound 也算自带出声");
        });

        run.Case("对白分页：控制码零宽、按可见字切页、换行由分页承担", () =>
        {
            float Measure(string text) => text.Length * 10f;

            var (visible, offsets) = DialoguePager.VisibleIndex("$A红字$B普通");
            run.Equal("红字普通", visible, "控制码不进可见文本");
            run.Equal(2, offsets[0], "首字在原文里的下标跳过 $A");
            run.Equal(8, offsets[^1], "末尾多一项指向原文长度");

            run.Equal("一二", DialoguePager.TypedIndex("一&N二").Text, "换行不计入逐字进度");
            run.Equal(2, DialoguePager.TypedLength("一&N二"), "逐字长度只数可见字符");

            var lines = DialoguePager.WrapText("一二三", 25f, Measure);
            run.Equal("一二|三", string.Join("|", lines), "2.5 个字宽只放得下两个字");

            var pages = DialoguePager.Pages("一二三四五六七", 30f, 1, Measure);
            run.Equal("一二三|四五六|七", string.Join("|", pages.Select(page => page.Text)),
                "三字一行、一行一页");

            var broken = DialoguePager.Pages("一二&N三四", 30f, 1, Measure);
            run.Equal("一二|三四", string.Join("|", broken.Select(page => page.Text)),
                "显式换行断页，符号本身不留在页面里");

            // ⑥ 页首控制码跟着这一页走（否则首段字色退回基础色）。
            // 页尾的控制码按原文下标切，会留在前一页末尾：`$B` 只是「结束本段颜色」，
            // 没有可见字符，跟着上一页走不影响显示。
            var coded = DialoguePager.Pages("$A一二三$B四", 30f, 1, Measure);
            run.Equal("$A一二三$B|四", string.Join("|", coded.Select(page => page.Text)),
                "页首控制码跟着这一页，页尾色段结束码留在前页");

            run.Equal(1, DialoguePager.Pages("", 30f, 3, Measure).Count, "空句仍给一页");

            var map = DialoguePager.TypedToVisibleMap("一二&N三四");
            run.Equal(5, map.Length, "映射长度 = 可打字字符数 + 1");
            run.Equal(3, map[2], "打完两个字时，那个换行已经显示出来了");
            run.Equal(5, map[^1], "打完末字时整页字符都在");
        });

        run.Case("状态图标：左下起往左排、最后 30 帧每 4 帧闪一次，皮肤段能解析", () =>
        {
            var (x0, y0) = BuffIconRules.Position(24f, 27f, 48f, 0);
            run.Equal(-12f, x0, "第一枚骑在面板左缘上");
            run.Equal(24f, y0, "下边缘齐面板底边");
            run.Equal(-39f, BuffIconRules.Position(24f, 27f, 48f, 1).X, "第二枚再往左 27");
            run.Equal(-66f, BuffIconRules.Position(24f, 27f, 48f, 2).X, "第三枚继续往左");

            run.Equal(0.0, BuffIconRules.RemainingFrames(0, 60), "到点算 0 帧");
            run.Equal(1.0, BuffIconRules.RemainingFrames(60, 60), "一整帧");
            run.Equal(2.0, BuffIconRules.RemainingFrames(61, 60), "多一点也要算一帧");
            run.Equal(0.0, BuffIconRules.RemainingFrames(-100, 60), "负数按 0");

            run.True(!BuffIconRules.Blinking(31, 4), "还剩 31 帧不闪");
            run.True(!BuffIconRules.Blinking(30, 0), "窗口内第一个周期不隐藏");
            run.True(BuffIconRules.Blinking(30, 4), "第二个周期隐藏");
            run.True(!BuffIconRules.Blinking(30, 8), "第三个周期又不隐藏");
            run.True(BuffIconRules.Blinking(10, 12), "第四周期隐藏");

            var root = FindContentRoot();
            if (root is null) return;

            var skin = JsonSerializer.Deserialize<StatusHudSkin>(
                File.ReadAllText(Path.Combine(root, "content", "status-hud.json")), SaveGameStore.JsonOptions)!;
            run.Equal(24f, skin.BuffIcons.Size, "图标边长 24");
            run.Equal(27f, skin.BuffIcons.Step, "图标间距 27");
            run.Equal(37, skin.BuffIcons.Catalog.Count, "37 个状态图标");
            run.True(skin.BuffIcons.Catalog.ContainsKey(PartyScrolls.Potential));
            run.True(skin.BuffIcons.Catalog.ContainsKey(PartyScrolls.Experience));
            run.True(skin.BuffIcons.Catalog.ContainsKey("aimed-shot"), "认得出 aimed-shot 的图标");
        });

        run.Case("地名条底衬：贴着文字收窄、下限 120 上限 480、名条里居中", () =>
        {
            run.Equal(158f, NameBannerRules.BackdropWidth(126f), "七字地名 126 宽 → 158");
            run.Equal(120f, NameBannerRules.BackdropWidth(0f), "没字也留一条最短的");
            run.Equal(120f, NameBannerRules.BackdropWidth(40f), "两三个字也顶到下限");
            run.Equal(480f, NameBannerRules.BackdropWidth(448f), "刚好到上限");
            run.Equal(480f, NameBannerRules.BackdropWidth(2000f), "超长名字不再加宽");

            run.Equal(161f, NameBannerRules.BackdropLeft(126f), "158 宽的底衬居中在 161");
            run.Equal(0f, NameBannerRules.BackdropLeft(2000f), "顶到上限时贴齐左缘");
            run.Equal(180f, NameBannerRules.BackdropLeft(0f), "最短的底衬也居中");

            run.Equal(3f, NameBannerRules.BackdropTop(34f), "28 高在 34 高的名条里上边距 3");
        });

        run.Case("选项面板：底边 620、顶边 20，装不下时从列表里扣，居中也不越界", () =>
        {
            run.Equal(300f, ChoiceGeometry.PanelHeight(300f), "短面板按内容");
            run.Equal(600f, ChoiceGeometry.PanelHeight(600f), "刚好到上限");
            run.Equal(600f, ChoiceGeometry.PanelHeight(900f), "超长也压到上限");

            run.Equal(320f, ChoiceGeometry.Top(300f), "300 高的面板顶边在 320");
            run.Equal(20f, ChoiceGeometry.Top(900f), "顶到上限时顶边就是 20");

            run.Equal(272f, ChoiceGeometry.ListViewport(400f, 272f, 34f), "八行放得下就全放");
            run.Equal(120f, ChoiceGeometry.ListViewport(120f, 272f, 34f), "剩余空间不够就吃剩余");
            run.Equal(34f, ChoiceGeometry.ListViewport(5f, 272f, 34f), "至少留一行");

            run.Equal(170f, ChoiceGeometry.CenteredTop(300f, 640f), "300 高居中在 170");
            run.Equal(20f, ChoiceGeometry.CenteredTop(900f, 640f), "超高时顶边被夹到 20");
            run.Equal(20f, ChoiceGeometry.CenteredTop(640f, 640f), "正好满高时也从 20 起");
        });

        run.Case("屏幕即时提示：1.8 秒、三成屏高居中、末四帧按台阶淡出", () =>
        {
            run.Equal(1800, InstantMessages.DurationMs, "30 帧 × 60 毫秒");

            var (x, y) = InstantMessages.Point(960f, 640f);
            run.Equal(480f, x, "960 宽的中点");
            run.Equal(192f, y, "640 高的三成");
            run.Equal(240f, InstantMessages.Point(480f, 480f).X, "窄屏也居中");

            run.Equal(1f, InstantMessages.Alpha(1800), "刚出现时全不透明");
            run.Equal(1f, InstantMessages.Alpha(240), "还剩 4 帧仍全不透明");
            run.Equal(0.75f, InstantMessages.Alpha(180), "3 帧 → 0.75");
            run.Equal(0.5f, InstantMessages.Alpha(120), "2 帧 → 0.5");
            run.Equal(0.25f, InstantMessages.Alpha(60), "1 帧 → 0.25");
            run.Equal(0f, InstantMessages.Alpha(0), "到点不画");
            run.Equal(0.25f, InstantMessages.Alpha(1), "多一点点也算 1 帧");
        });

        run.Case("拾取飘字：节奏、行距、右缘翻面与稀有度颜色", () =>
        {
            run.Equal(32, PickupMessageRules.Limit, "等待 + 在演最多 32 条");
            run.Equal(120, PickupMessageRules.SpacingMs, "相邻两条错开 120ms");
            run.Equal(2400, PickupMessageRules.TotalMs, "停 1440 + 飘 960");

            run.Equal(0f, PickupMessageRules.LiftAt(0), "刚出现不上飘");
            run.Equal(0f, PickupMessageRules.LiftAt(1440), "停留期结束才开始飘");
            run.Near(8f, PickupMessageRules.LiftAt(1440 + 480), 1e-4f, "上飘半程 8px");
            run.Equal(16f, PickupMessageRules.LiftAt(2400), "到寿飘满 16px");
            run.Equal(16f, PickupMessageRules.LiftAt(9999), "超时不无限飘");

            run.Equal(0, PickupMessageRules.RowFor([]), "没人占用用第 0 行");
            run.Equal(2, PickupMessageRules.RowFor([0, 1, 3]), "跳过被占的行");

            run.Equal(120f, PickupMessageRules.AnchorX(100f, 0f, 320f, 0f), "常规在锚点右侧 +20");
            run.Equal(161f, PickupMessageRules.AnchorX(260f, 0f, 320f, 0f), "260 距右缘 60 < 100 → 翻到左侧 −99");
            run.Equal(130f, PickupMessageRules.AnchorX(100f, 0f, 320f, 10f), "头顶锚点也计入偏移");
            run.Equal(201f, PickupMessageRules.AnchorX(300f, 0f, 320f, 0f), "300 距右缘 20 → 翻面 201");

            run.Equal(-37f, PickupMessageRules.AnchorY(0f, 0f, 0, 0f), "基线 −37");
            run.Equal(-13f, PickupMessageRules.AnchorY(0f, 0f, 2, 0f), "第 2 行往下 24");

            run.True(PickupMessageRules.ItemNameColor(null) is null, "无稀有度用基础色");
            run.True(PickupMessageRules.ItemNameColor(0) is null, "0 号也用基础色");
            run.Equal("#4eff00", PickupMessageRules.ItemNameColor(1), "1 号绿");
            run.Equal("#00b4ff", PickupMessageRules.ItemNameColor(2), "2 号蓝");
            run.Equal("#ffe600", PickupMessageRules.ItemNameColor(3), "3 号黄");
            run.Equal("#9c00ff", PickupMessageRules.ItemNameColor(4), "4 号紫");
            run.True(PickupMessageRules.ItemNameColor(9) is null, "超出表也回基础色");
        });

        run.Case("键位偏好：任一条不合法就整份弃用", () =>
        {
            var store = new Dictionary<string, string>(StringComparer.Ordinal);
            string Read(string key) => store.TryGetValue(key, out var text) ? text : string.Empty;
            void Write(string key, string text) => store[key] = text;

            store["control-layout.json"] =
                "{\"version\":1,\"positions\":{\"attack\":{\"x\":0.5,\"y\":0.25},\"swap\":{\"x\":0.7,\"y\":0.1}}}";
            var good = new ControlLayoutPreferences(Read, Write);
            run.Equal(2, good.Snapshot.Count, "两条都读回来");
            run.Near(0.5f, good.Snapshot["attack"].X, 1e-6f, "普攻的横坐标");

            store["control-layout.json"] =
                "{\"version\":1,\"positions\":{\"attack\":{\"x\":0.5,\"y\":0.25},\"swap\":{\"x\":1.4,\"y\":0.1}}}";
            var outOfRange = new ControlLayoutPreferences(Read, Write);
            run.Equal(0, outOfRange.Snapshot.Count, "越界一条就整份丢");

            store["control-layout.json"] =
                "{\"version\":1,\"positions\":{\"attack\":{\"x\":0.5,\"y\":0.25},\"jump\":{\"x\":0.2,\"y\":0.2}}}";
            var unknownId = new ControlLayoutPreferences(Read, Write);
            run.Equal(0, unknownId.Snapshot.Count, "陌生 id 也整份丢");

            store["control-layout.json"] = "{\"version\":2,\"positions\":{\"attack\":{\"x\":0.5,\"y\":0.25}}}";
            var wrongVersion = new ControlLayoutPreferences(Read, Write);
            run.Equal(0, wrongVersion.Snapshot.Count, "版本不符整份丢");
        });

        run.Case("演出镜头：按距离算滚动时长，短距 12 像素／帧、长距按十分之一", () =>
        {
            run.Equal(0, StoryCamera.DurationMs(0), "原地不动不用滚");
            run.Equal(0, StoryCamera.DurationMs(0.009), "不足 0.01 也算不用滚");
            run.Equal(60, StoryCamera.DurationMs(6), "半帧的活也按一帧算");
            run.Equal(60, StoryCamera.DurationMs(12), "一帧 12 像素");
            run.Equal(600, StoryCamera.DurationMs(120), "刚好 120：10 帧");
            run.Equal(600, StoryCamera.DurationMs(240), "240：步长 24，仍是 10 帧");
            run.Equal(660, StoryCamera.DurationMs(121), "刚过 120：步长 12，向上取整成 11 帧");
            run.Equal(600, StoryCamera.DurationMs(600), "600：步长 60，10 帧");
        });

        run.Case("头顶双条：槽宽按公式取整，皮肤里的 overhead 段能解析", () =>
        {
            run.Equal(8f, GaugeRules.Width(5, 10, 16f), "半血填一半");
            run.Equal(16f, GaugeRules.Width(12, 10, 16f), "超过上限按满格算");
            run.Equal(0f, GaugeRules.Width(-3, 10, 16f), "负血量按空槽");
            run.Equal(0f, GaugeRules.Width(5, 0, 16f), "上限为零时整条为空");
            run.Equal(5f, GaugeRules.Width(1, 3, 16f), "5.33 向下取整成 5，贴图交界不落在小数上");

            var root = FindContentRoot();
            if (root is null) return;

            var skin = JsonSerializer.Deserialize<StatusHudSkin>(
                File.ReadAllText(Path.Combine(root, "content", "status-hud.json")), SaveGameStore.JsonOptions)!;
            run.Equal(18f, skin.Overhead.Frame.Width, "底框宽 18");
            run.Equal(-9f, skin.Overhead.Frame.X, "底框以锚点为中（x = -9）");
            var frame = skin.Overhead.Frame;
            var health = skin.Overhead.Health;
            var mana = skin.Overhead.Mana;
            run.True(skin.Overhead.Leader.X < frame.X, "操控标记露在左边");
            run.True(health.Y > frame.Y && health.Y + health.Height < mana.Y, "两条之间留出间隔");
            run.True(mana.Y + mana.Height < frame.Y + frame.Height, "蓝条在边框内");
            run.True(health.Height > 0 && mana.Height > 0, "血蓝条高度有效");
            run.True(health.Color != mana.Color, "生命和魔法能按颜色区分");
            foreach (var bar in new[] { health, mana })
                run.True(bar.X > frame.X && bar.X + bar.Width < frame.X + frame.Width, "满格仍留出两侧描边");

            foreach (var key in new[] { "overhead-frame", "overhead-leader", "overhead-health", "overhead-mana" })
            {
                var path = skin.Assets.GetValueOrDefault(key);
                run.True(path is not null && File.Exists(Path.Combine(root, path)),
                    $"{key} 的图要在 assets 里真的有");
            }
        });

        run.Case("普攻连打：站定才接下一击，摇杆一动或目标没了就停", () =>
        {
            var repeat = new BasicAttackRepeat();
            var idle = CombatState.Idle;
            var attacking = CombatState.Attacking;
            var approaching = CombatState.Approaching;

            run.False(repeat.Next("enemy-1", idle), "没 engage 时不该自动出手");
            run.False(repeat.Active, "没 engage 时门是关的");

            repeat.Engage();
            run.True(repeat.Next("enemy-1", idle), "站定且目标还在，接下一击");
            run.False(repeat.Next("enemy-1", attacking), "动作没回到 idle 就不接");

            run.False(repeat.Next("enemy-1", approaching), "追近途中不接");

            repeat.Release();
            repeat.Engage();
            run.False(repeat.Next(null, idle), "目标没了就不再接");
            run.False(repeat.Next("enemy-1", idle), "目标没了会自己解除，不会自己恢复");
            run.False(repeat.Active, "解除之后门是关的");

            repeat.Engage();
            repeat.Release();
            run.False(repeat.Next("enemy-1", idle), "摇杆一动之后不再连打");

            repeat.Engage();
            run.False(repeat.Next("", idle), "空串目标按没有目标处理");
        });

        run.Case("NPC 功能表：51 条功能，npc-39 绑的是拔剑", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            using var document = JsonDocument.Parse(
                File.ReadAllText(Path.Combine(root, "content", "npc-functions.json")));
            var catalog = NpcFunctionCatalog.Parse(document.RootElement);

            run.Equal(51, catalog.Functions.Length, "功能表条目数");
            run.Equal("试图拔出插在地上的剑！", catalog.Of(44)!.Name, "功能 44 的名字");
            run.Equal(2807, catalog.Of(44)!.TextId, "功能 44 的文本 id");

            var sword = catalog.ActionOf("npc-39");
            run.Equal(44, sword?.Index ?? -1, "npc-39 走拔剑");
            run.Equal(NpcFunctionBehavior.PullSword, sword?.Behavior?.Kind);
            if (sword?.Behavior is not { } behavior) throw new InvalidDataException("拔剑奖励未配置");
            var (hero, party) = ReadParty(root, "dark-knight");
            foreach (var range in behavior.Rewards)
                run.True(hero.Bag.Catalog.Items.ContainsKey(range.Item), $"缺少奖励 {range.Item}");
            string? Reward(int roll) => NpcFunctionCatalog.RewardFor(sword, roll);
            run.Null(Reward(0));
            run.Equal("sp-armor-enhance-scroll", Reward(9));
            run.Equal("sp-weapon-enhance-scroll", Reward(10));
            run.Equal("elixir", Reward(40));
            run.Equal("hero-emblem", Reward(80));
            run.Equal("jewel-of-catharsis", Reward(159));
            run.Equal("fruit-of-cause", Reward(160));
            run.Equal("fruit-of-cause", Reward(319));
            run.Equal("leaf-of-life", Reward(320));
            run.Equal("leaf-of-life", Reward(499));
            run.Equal("sp-armor-enhance-scroll", Reward(500));
            run.Null(Reward(501));

            var session = new Session { Bag = hero.Bag, Hero = hero, Journal = new QuestJournal(), Party = party };
            var broken = new NpcFunction { Behavior = new NpcFunctionBehavior { Rewards = [new(500, "unknown")] } };
            run.Throws(() => PropVisits.PullSword(session, "sword", broken, () => 1), "物品定义不存在");
            run.False(session.Props.IsConsumed(session.MapId, "sword"));
            var before = hero.Bag.Count("leaf-of-life");
            run.Equal("leaf-of-life", PropVisits.PullSword(session, "sword", sword, () => 320));
            run.Null(PropVisits.PullSword(session, "sword", sword, () => throw new Exception("重复掷骰")));
            run.Equal(before + 1, hero.Bag.Count("leaf-of-life"));

            // 商人、融合器、宝箱那些功能都有别的入口，不能在这里抢走。
            run.Null(catalog.ActionOf("npc-0"), "武器商人不是功能交互");
            run.Null(catalog.ActionOf("npc-428"), "融合器不是功能交互");
            run.Null(catalog.ActionOf("npc-9999"), "不存在的 NPC");

            run.Equal(2, catalog.FunctionsOf("npc-17").Count, "npc-17 有两条功能");
        });

        run.Case("NPC 功能表：没有实现的行为在加载时报错", () =>
        {
            const string json = """
                {"version":1,
                 "functions":[{"index":0,"textId":1,"name":"试试","params":[0,0,1]}],
                 "npcs":{"npc-1":[0]},
                 "behaviors":{"0":{"kind":"teleport"}}}
                """;
            var thrown = false;
            try { NpcFunctionCatalog.Parse(JsonDocument.Parse(json).RootElement); }
            catch (InvalidOperationException) { thrown = true; }
            run.True(thrown, "未知行为种类被拦下");
        });

        run.Case("一次性摆放：拔过的剑记住，存档往返不丢", () =>
        {
            var props = new PropVisits();
            run.True(props.Consume("delos-cave", "sword-001"), "第一次消耗");
            run.False(props.Consume("delos-cave", "sword-001"), "同一把剑不会再消耗一次");
            run.True(props.IsConsumed("delos-cave", "sword-001"));
            run.False(props.IsConsumed("delos-cave", "sword-002"), "别的摆放不受影响");
            run.False(props.IsConsumed("other-map", "sword-001"), "换图按新摆放算");

            var restored = new PropVisits();
            restored.RestoreState(props.CaptureState());
            run.True(restored.IsConsumed("delos-cave", "sword-001"), "读档后仍然算拔过");
            run.Equal(1, restored.Consumed.Count);
        });

        run.Case("旅馆：余额不足不恢复，原地满状态不扣款，出行确认只扣一次", () =>
        {
            var root = FindContentRoot() ?? throw new DirectoryNotFoundException("public");
            var (hero, party) = ReadParty(root, "dark-knight");
            var session = new Session { Bag = hero.Bag, Hero = hero, Journal = new QuestJournal(), Party = party };
            hero.SetHealth(1);
            session.GainMoney(19_999);
            run.Throws(() => Inn.Rest(session, false), "金币不足");
            run.Equal(1, hero.Player.Health);
            run.Equal(19_999, session.Money);
            session.GainMoney(1);
            run.Equal(1, Inn.Rest(session, false));
            run.Equal(0, session.Money);
            run.Equal(hero.Player.MaxHealth, hero.Player.Health);
            session.GainMoney(20_000);
            run.Equal(0, Inn.Rest(session, false));
            run.Equal(20_000, session.Money);
            run.Throws(() => Inn.Rest(session, true), "没有旅店路线");
            session.EnterMap("kamuran-village-inn-29c0e2b1", Vec2.Zero, "south");
            Inn.Rest(session, true);
            run.Equal(0, session.Money);

            run.Equal(8, Inn.Routes.Count);
            foreach (var (source, destination) in Inn.Routes)
            {
                var file = Path.Combine(root, "content", "maps", destination.MapId + ".json");
                var map = JsonSerializer.Deserialize<MapDefinition>(File.ReadAllText(file)) ?? throw new InvalidDataException();
                run.True(new CollisionGrid(map).CanStandOnTerrain(destination.Position.X, destination.Position.Y),
                    $"{source} 到 {map.Id} 不能落脚");
                run.False(map.Exits.Any(exit =>
                    destination.Position.X >= exit.X && destination.Position.X < exit.X + exit.Width &&
                    destination.Position.Y >= exit.Y && destination.Position.Y < exit.Y + exit.Height),
                    $"{source} 到 {map.Id} 会直接触发出口");
            }
        });

        run.Case("队伍恢复：回满和按比例复活", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            var stats = ReadStats(root);
            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            var companions = JsonSerializer.Deserialize<CompanionCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "companions.json")))!;
            var hero = new BattleCharacter("dark-knight", stats, items);
            var party = new PartyRoster(hero, stats, items, companions, () => { });

            hero.SetHealth(1);
            hero.SetMana(0);
            run.True(party.RestAll() > 0, "有需要恢复的人");
            run.Equal(hero.Player.MaxHealth, hero.Player.Health, "主角回满");
            run.Equal(hero.Player.MaxMana, hero.Player.Mana, "魔力回满");
            run.Equal(0, party.RestAll(), "都满了再休息没有变化");

            var story = companions.Definitions.Values.First(definition => definition.SourceOrDefault == "story");
            var member = party.JoinStory(story.Id);
            member.SetHealth(0);
            run.False(party.Alive(member.Id), "同伴倒下");
            run.Equal(1, party.ReviveFallen(50), "复活一名同伴");
            run.True(party.Alive(member.Id), "活过来了");
            run.Equal((int)Math.Floor(member.Player.MaxHealth * 0.5), member.Player.Health, "按比例回血");
            run.Equal(0, party.ReviveFallen(50), "没有倒下的人就什么都不做");
        });

        run.Case("招募事实：用徽章招到人，recruit 目标就记数（勇士徽章那条主线）", () =>
        {
            var root = FindContentRoot();
            if (root is null) { Console.WriteLine("      跳过：没找到 public/content"); return; }

            const string json = """
            {
              "scripts": {},
              "quests": [
                { "id": "q-recruit", "title": "勇士徽章", "completion": "all",
                  "goals": [ { "id": "objective", "kind": "recruit",
                               "target": "shadow-mercenary-emblem", "quantity": 1 } ] }
              ]
            }
            """;

            var campaign = JsonSerializer.Deserialize<CampaignContent>(json)!;
            var stats = ReadStats(root);
            var items = JsonSerializer.Deserialize<ItemCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "items.json")))!;
            var companions = JsonSerializer.Deserialize<CompanionCatalog>(
                File.ReadAllText(Path.Combine(root, "content", "companions.json")))!;
            var hero = new BattleCharacter("dark-knight", stats, items);
            var journal = new QuestJournal(campaign) { Bag = hero.Bag };
            var tracker = new QuestTracker(campaign, journal);
            var party = new PartyRoster(hero, stats, items, companions, () => { },
                onRecruited: (itemId, _) => tracker.ReportRecruit(itemId));

            journal.Accept("q-recruit", "script");
            hero.Bag.Add("shadow-mercenary-emblem");
            var emblem = hero.Bag.Entries.Last(entry => entry.ItemId == "shadow-mercenary-emblem");
            run.Equal(0, tracker.CountOf("q-recruit", "objective"), "还没招人，目标不该动");

            var (member, _) = party.Recruit(emblem.Id, () => 0.5);

            run.Equal(1, tracker.CountOf("q-recruit", "objective"), "招到人记一次");
            run.Equal(QuestStatus.Ready, journal.StatusOf("q-recruit"), "任务转可交付");
            run.Equal(0, hero.Bag.Count("shadow-mercenary-emblem"), "徽章用掉了");
            run.True(party.Get(member.Id) is not null, "人进了名册");
        });

        run.Case("标题页动画：六层的阈值与增量照反汇编，A/C 只涨不落、其余四层来回", () =>
        {
            // 依据 SO_REVERSE.md §19.2：六块的阈值 0x3B/0x31/0x3B/0x1D/0x31/0x27。
            // A、C 两块的 mvneq/movne 立即数是 #1/#2（都是正的，只涨不落，锯齿）；
            // B/D/E/F 是 #-1/#1（来回摆）。把 A/C 当成「涨 2 落 1」是解错了语义。
            var animation = new TitleAnimation();
            run.Equal(6, animation.Layers.Count, "六层振荡");

            int[] thresholds = [59, 49, 59, 29, 49, 39];
            bool[] alwaysRise = [true, false, true, false, false, false];
            for (var i = 0; i < 6; i++)
            {
                run.Equal(thresholds[i], animation.Layers[i].Threshold, $"第 {i} 层阈值");
                run.Equal(alwaysRise[i], animation.Layers[i].AlwaysRise, $"第 {i} 层是否只涨不落");
            }

            run.Equal(1, animation.Layers[0].StepWhenZero, "A 方向 0 加 1");
            run.Equal(2, animation.Layers[0].StepWhenOne, "A 方向 1 加 2");
            run.Equal(-1, animation.Layers[1].StepWhenZero, "B 方向 0 减 1");
            run.Equal(1, animation.Layers[1].StepWhenOne, "B 方向 1 加 1");

            // 初值（0xD7A28–0xD7A60 的置数段）：透明度 60/50/60/30/50/40、计步 0/90/90/180/0/180、
            // 六个方向字节都置 1。早先这一列被读成了计步初值、透明度全写 0，六层就会同步明灭。
            int[] opacities = [60, 50, 60, 30, 50, 40];
            int[] steps = [0, 90, 90, 180, 0, 180];
            for (var i = 0; i < 6; i++)
            {
                run.Equal(opacities[i], animation.Layers[i].Opacity, $"第 {i} 层初始透明度");
                run.Equal(steps[i], animation.Layers[i].Step, $"第 {i} 层初始计步");
                run.Equal(1, animation.Layers[i].Direction, $"第 {i} 层初始方向");
            }
        });

        run.Case("标题页动画：透明度撞到 100 清零并把方向置 0", () =>
        {
            var atTop = new TitleLayer(100, 0, 1, 29, -1, 1, false);
            atTop.Advance();
            run.Equal(0, atTop.Opacity, "在 100 上再加 1 就归零");
            run.Equal(0, atTop.Direction, "归零后方向置 0");

            // 只涨不落的那两层：从 0 一路涨到 100 附近再清零，中途不该回落。
            var zigzag = new TitleLayer(0, 0, 0, 59, 1, 2, true);
            var previous = 0;
            var sawReset = false;
            for (var frame = 0; frame < 200; frame++)
            {
                zigzag.Advance();
                if (zigzag.Opacity == 0 && previous > 50) sawReset = true;
                run.True(zigzag.Opacity >= previous || zigzag.Opacity == 0, "只涨不落的层不该中途回落");
                previous = zigzag.Opacity;
            }
            run.True(sawReset, "涨到顶后应当出现过清零");
        });

        run.Case("标题页动画：掉到阈值以下把方向置 1，alpha 是 100 减透明度", () =>
        {
            var layer = new TitleLayer(31, 0, 0, 29, -1, 1, false);
            layer.Advance();
            run.Equal(30, layer.Opacity, "方向 0 减一格");
            run.Equal(0, layer.Direction, "还没到阈值，方向不变");
            layer.Advance();
            run.Equal(29, layer.Opacity, "到阈值");
            run.Equal(1, layer.Direction, "到阈值就置 1");

            run.Near(1f, new TitleLayer(0, 0, 0, 29, -1, 1, false).Alpha, 1e-6f, "透明度 0 → alpha 1");
            run.Near(0f, new TitleLayer(100, 0, 0, 29, -1, 1, false).Alpha, 1e-6f, "透明度 100 → alpha 0");
        });

        run.Case("标题页动画：初相位把六层错开，同一帧里透明度互不相同", () =>
        {
            var animation = new TitleAnimation();
            var start = animation.Layers.Select(layer => layer.Opacity).ToArray();
            run.True(start.Distinct().Count() > 1, "初始透明度应当互不相同");

            // 跑一阵之后六层的透明度不该还完全同步——否则画面上就是六团一起明灭。
            for (var frame = 0; frame < 30; frame++) animation.Advance();
            var now = animation.Layers.Select(layer => layer.Opacity).ToArray();
            run.True(now.Distinct().Count() > 1, "推进 30 帧后六层仍然错开");

            for (var frame = 0; frame < 360; frame++) animation.Advance();
            foreach (var layer in animation.Layers)
                run.True(layer.Step is >= 0 and < TitleLayer.StepPeriod, "计步器留在 0..359");
        });

        run.Case("世界旅行：进入入口地图记访问，同图重进幂等，离图不丢", () =>
        {
            var travel = new WorldTravel();
            run.Equal(0, travel.Visited.Count);

            travel.EnterMap("shadow-camp", new Vec2(120, 312), "south");
            run.True(travel.IsVisited("shadow-camp"), "进入入口地图即标记已访问");
            run.Equal(1, travel.Visited.Count, "只记一个地点");

            travel.EnterMap("shadow-camp", new Vec2(40, 40), "east");
            run.Equal(1, travel.Visited.Count, "同图重进不重复计");

            travel.EnterMap("shadow-forest-west", new Vec2(20, 20), "south");
            run.Equal(1, travel.Visited.Count, "经过普通地图不产生新地点");
            run.Null(travel.PlaceAt("shadow-forest-west"), "普通地图不算主要地点");

            travel.EnterMap("sanctus-church", new Vec2(136, 328), "east");
            run.Equal(2, travel.Visited.Count, "第二个主要地点记进去");
            run.Equal("shadow-camp", travel.PlaceAt("shadow-camp")?.Id, "入口地图能反查地点");
            run.Equal("sanctus-church", travel.PlaceAt("sanctus-church")?.Id);
        });
    }
}
