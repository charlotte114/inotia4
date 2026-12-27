namespace Inotia4.Domain.Tests;

using static TestData;

internal static class ControlLayoutTests
{
    public static void Register(Harness run)
    {
        run.Case("菜单导航：六个页签互不遮挡，给关闭钮和面板留出空间", () =>
        {
            run.Equal(6, MenuTabs.All.Select(tab => tab.Page).Distinct().Count());
            run.True(MenuTabs.Width <= MenuTabs.Stride);
            var right = MenuTabs.FirstX + (MenuTabs.All.Length - 1) * MenuTabs.Stride + MenuTabs.Width;
            run.True(right <= 928f);
            run.True(MenuTabs.Y + MenuTabs.Height <= 156f);
        });

        run.Case("新手操作：移动、交谈、菜单、升级只提示一次，切图和读档保留", () =>
        {
            var session = new Session { Bag = new Bag(), Journal = new QuestJournal() };
            session.EnterMap("shadow-camp", Vec2.Zero, "south");
            run.Equal(TutorialHint.Movement, session.TakeTutorialHint(false, false));
            run.Equal(TutorialHint.None, session.TakeTutorialHint(false, false));
            run.Equal(TutorialHint.Talk, session.TakeTutorialHint(false, true));
            var saved = session.CapturePersistentState();
            session.EnterMap("shadow-forest-west", Vec2.Zero, "south");
            run.Equal(TutorialHint.None, session.TakeTutorialHint(false, true));
            var resumed = new Session { Bag = new Bag(), Journal = new QuestJournal() };
            resumed.RestoreState(saved);
            run.Equal(TutorialHint.None, resumed.TakeTutorialHint(false, true));
            run.Equal(TutorialHint.Menu, resumed.TakeTutorialHint(true, false));
            resumed.PlayerLevel = 2;
            run.Equal(TutorialHint.LevelUp, resumed.TakeTutorialHint(false, false));
            run.Equal(TutorialHint.All, resumed.SeenHints);
            run.Equal(TutorialHint.None, resumed.TakeTutorialHint(true, true));
            run.Equal(TutorialHint.None, resumed.TakeTutorialHint(false, true));
        });

        run.Case("区域地图：交付只指向开放出口，完成或放弃后不再指路", () =>
        {
            var world = new WorldIndex { Maps = [new MapEntry { Id = "A" }, new MapEntry { Id = "B" }] };
            var map = new MapDefinition { Id = "A", Exits = [new MapExit { Width = 16, Height = 16, Destination = "B" }] };
            var links = new MapConnections(new Dictionary<string, string[]>());
            var quest = new QuestDefinition { Places = JsonSerializer.Deserialize<JsonElement>("""
                {"ready":{"type":"alternatives","spots":[{"map":"B","x":8,"y":8}]}}
                """) };
            MapGuide Guide(QuestStatus status, bool open = true)
            {
                var guide = new MapGuide(map, Vec2.Zero, world, links, _ => open);
                guide.Track(quest, status);
                return guide;
            }
            var ready = Guide(QuestStatus.Ready);
            run.Equal(new Vec2(8, 8), ready.Gates.Single().Position);
            run.Equal("B", ready.Objectives.Single().Route?.First);
            run.Null(Guide(QuestStatus.Ready, false).Objectives.Single().Route);
            run.Equal(0, Guide(QuestStatus.Completed).Objectives.Count);
            run.Equal(0, Guide(QuestStatus.Available).Objectives.Count);
            run.Null(Guide(QuestStatus.Active).Objectives.Single().MapId);
        });

        run.Case("画面开关默认全开，只有显式写 false 才算关", () =>
        {
            var storage = new MemoryStorage();
            var settings = new DisplaySettings(storage.Read, storage.Write);
            run.True(settings.Fps);
            run.True(settings.CriticalDecorations);

            storage.Set("display-settings.json", """{"fps":false}""");
            var half = new DisplaySettings(storage.Read, storage.Write);
            run.False(half.Fps);
            run.True(half.CriticalDecorations && half.Weather);

            storage.Set("display-settings.json", "{oops");
            var broken = new DisplaySettings(storage.Read, storage.Write);
            run.True(broken.Fps && broken.CriticalDecorations);
        });

        run.Case("画面开关写回存储，另一份实例读得到", () =>
        {
            var storage = new MemoryStorage();
            var settings = new DisplaySettings(storage.Read, storage.Write);
            var changes = 0;
            settings.WeatherChanged += _ => changes++;
            settings.SetWeather(false);
            settings.SetWeather(false);
            run.Equal(1, changes);
            settings.SetFps(false);
            settings.SetCriticalDecorations(false);

            var text = storage.Read("display-settings.json") ?? string.Empty;
            run.True(text.Contains("\"fps\":false") && text.Contains("\"criticalDecorations\":false"));

            var reloaded = new DisplaySettings(storage.Read, storage.Write);
            run.True(!reloaded.Fps && !reloaded.CriticalDecorations && !reloaded.Weather);
        });

        run.Case("移动方式默认摇杆，改十字键会写盘并只通知一次", () =>
        {
            var storage = new MemoryStorage();
            var settings = new ControlSettings(storage.Read, storage.Write);
            run.Equal(MoveControlStyle.Stick, settings.MoveStyle);

            var notified = 0;
            using var subscription = settings.Subscribe(_ => notified += 1);
            settings.SetMoveStyle(MoveControlStyle.Dpad);
            run.Equal(1, notified);
            settings.SetMoveStyle(MoveControlStyle.Dpad);
            run.Equal(1, notified, "同值重复设置不再通知");

            var reloaded = new ControlSettings(storage.Read, storage.Write);
            run.Equal(MoveControlStyle.Dpad, reloaded.MoveStyle);
            run.True((storage.Read("control-settings.json") ?? string.Empty).Contains("\"moveStyle\":\"dpad\""));

            storage.Set("control-settings.json", """{"moveStyle":"wheel"}""");
            run.Equal(MoveControlStyle.Stick, new ControlSettings(storage.Read, storage.Write).MoveStyle);

            run.Equal(MoveControlStyle.Dpad, ControlSettings.Next(MoveControlStyle.Stick));
            run.Equal(MoveControlStyle.FourWay, ControlSettings.Next(MoveControlStyle.Dpad));
            run.Equal(MoveControlStyle.Stick, ControlSettings.Next(MoveControlStyle.FourWay));
            run.Equal("虚拟摇杆", ControlSettings.Describe(MoveControlStyle.Stick));
            run.Equal("十字按键", ControlSettings.Describe(MoveControlStyle.Dpad));
            run.Equal("四向移动", ControlSettings.Describe(MoveControlStyle.FourWay));

            settings.SetMoveStyle(MoveControlStyle.FourWay);
            run.Equal(MoveControlStyle.FourWay, new ControlSettings(storage.Read, storage.Write).MoveStyle,
                "四向移动要能存能读");
            run.True((storage.Read("control-settings.json") ?? string.Empty).Contains("\"moveStyle\":\"fourway\""));
        });

        run.Case("四向移动：任意方向压到上下左右，45° 边界归竖轴", () =>
        {
            run.Equal(Vec2.Zero, MoveDirection.Snap(Vec2.Zero), "不动就是不动");
            run.Equal(new Vec2(1f, 0f), MoveDirection.Snap(new Vec2(1f, 0.2f)), "偏右");
            run.Equal(new Vec2(-1f, 0f), MoveDirection.Snap(new Vec2(-1f, -0.2f)), "偏左");
            run.Equal(new Vec2(0f, 1f), MoveDirection.Snap(new Vec2(0.2f, 1f)), "偏下");
            run.Equal(new Vec2(0f, -1f), MoveDirection.Snap(new Vec2(-0.2f, -1f)), "偏上");

            run.Equal(new Vec2(0f, 1f), MoveDirection.Snap(new Vec2(1f, 1f)), "右下 45° 走竖轴");
            run.Equal(new Vec2(0f, -1f), MoveDirection.Snap(new Vec2(-1f, -1f)), "左上 45° 走竖轴");

            run.True(!MoveDirection.IsCardinal(MoveControlStyle.Stick), "摇杆不压方向");
            run.True(MoveDirection.IsCardinal(MoveControlStyle.Dpad), "十字键压方向");
            run.True(MoveDirection.IsCardinal(MoveControlStyle.FourWay), "四向移动压方向");
        });

        run.Case("键位解析：默认落点与覆盖项都按公式算", () =>
        {
            var viewport = new ControlViewport(960f, 640f, 0f, 0f, 0f, 0f);
            var defaults = ControlLayoutResolver.Resolve(viewport);
            run.Near(856f, defaults["attack"].X, 0.01f, "普攻中心 x = 960 - 104");
            run.Near(560f, defaults["attack"].Y, 0.01f, "普攻中心 y = 640 - 80");
            run.Near(129f, defaults["move"].X, 0.01f);
            run.Near(511f, defaults["move"].Y, 0.01f);
            run.Near(856f + 33f, defaults["slot-5"].X, 0.01f, "第六格按 SHORTCUT_OFFSETS 摆");

            var moved = ControlLayoutResolver.Resolve(viewport,
                new Dictionary<string, (float X, float Y)> { ["attack"] = (0.5f, 0.5f) });
            run.Near(480f, moved["attack"].X, 0.01f);
            run.Near(320f, moved["attack"].Y, 0.01f);
        });

        run.Case("键位覆盖项被限制在安全区内，归一化坐标可往返", () =>
        {
            var viewport = new ControlViewport(960f, 640f, 0f, 0f, 0f, 0f);

            var clamped = ControlLayoutResolver.Resolve(viewport,
                new Dictionary<string, (float X, float Y)> { ["attack"] = (0f, 0f) });
            run.Near(79.5f, clamped["attack"].X, 0.01f);
            run.Near(80f, clamped["attack"].Y, 0.01f);

            var normalized = ControlLayoutResolver.Normalize(viewport, "attack", 600f, 400f);
            run.Near(600f / 960f, normalized.X, 0.001f);
            run.Near(400f / 640f, normalized.Y, 0.001f);
            var round = ControlLayoutResolver.Resolve(viewport,
                new Dictionary<string, (float X, float Y)> { ["attack"] = normalized });
            run.Near(600f, round["attack"].X, 0.01f);
            run.Near(400f, round["attack"].Y, 0.01f);
        });

        run.Case("键位偏好：非法点被忽略，重置清空覆盖项", () =>
        {
            var storage = new MemoryStorage();
            var preferences = new ControlLayoutPreferences(storage.Read, storage.Write);
            var notified = 0;
            using var subscription = preferences.Subscribe(() => notified += 1);

            preferences.Set("attack", 0.5f, 0.5f);
            run.Equal(1, notified);
            run.True(preferences.Snapshot.ContainsKey("attack"));

            preferences.Set("attack", 1.5f, 0.5f);
            preferences.Set("nope", 0.5f, 0.5f);
            run.Equal(1, notified, "非法点与陌生 id 都直接忽略");

            preferences.Reset();
            run.Equal(0, preferences.Snapshot.Count);
            run.Equal(2, notified);
        });

        run.Case("按键大小：只缩放尺寸与间距，锚点不挪（贴边才内收）", () =>
        {
            var viewport = new ControlViewport(960f, 640f, 0f, 0f, 0f, 0f);
            var normal = ControlLayoutResolver.Resolve(viewport);
            var bigger = ControlLayoutResolver.Resolve(viewport, null, 1.3f);

            run.Near(856f, bigger["attack"].X, 0.01f, "放大后普攻横向不挪（右边还留得出余量）");
            run.Near(ControlLayouts.AttackWidth * 1.3f, bigger["attack"].Width, 0.01f, "普攻按 130% 铺开");
            run.Near(ControlLayouts.AttackWidth, normal["attack"].Width, 0.01f, "默认档就是原尺寸");

            // 竖直方向 100% 时本来就贴底（560+80=640），放大后要按放大后的半高往里收，不能被切掉。
            run.Near(560f, normal["attack"].Y, 0.01f, "默认档正好贴底边");
            run.Near(640f - ControlLayouts.AttackHeight * 1.3f / 2f, bigger["attack"].Y, 0.01f,
                "放大后仍贴底边，不切出去");

            run.Near(856f + 33f * 1.3f, bigger["slot-5"].X, 0.01f, "第六格跟着散开");
            run.Near(560f - 123f * 1.3f, bigger["slot-5"].Y, 0.01f);
            run.Near(94f * 1.3f, bigger["slot-5"].Width, 0.01f);
            run.True(100f * 1.3f >= 94f * 1.3f, "相邻两格的间距大于格子边长，六格不会叠住");

            var smaller = ControlLayoutResolver.Resolve(viewport, null, 0.7f);
            run.Near(856f - 342f * 0.7f, smaller["slot-0"].X, 0.01f, "缩小时格子往普攻收拢");

            run.Near(129f, normal["move"].X, 0.01f);
            run.Near(210f * 1.3f / 2f, bigger["move"].X, 0.01f, "摇杆底盘放大后贴着左边");
            run.Near(640f - 210f * 1.3f / 2f, bigger["move"].Y, 0.01f, "底边同理");
            run.Near(210f * 1.3f, bigger["move"].Width, 0.01f, "摇杆底盘放大");

            var clamped = ControlLayoutResolver.Resolve(viewport,
                new Dictionary<string, (float X, float Y)> { ["attack"] = (0f, 0f) }, 1.3f);
            run.Near(ControlLayouts.AttackWidth * 1.3f / 2f, clamped["attack"].X, 0.01f);

            var normalized = ControlLayoutResolver.Normalize(viewport, "slot-0", 700f, 500f, null, 1.3f);
            var round = ControlLayoutResolver.Resolve(viewport,
                new Dictionary<string, (float X, float Y)> { ["slot-0"] = normalized }, 1.3f);
            run.Near(700f, round["slot-0"].X, 0.01f);
            run.Near(500f, round["slot-0"].Y, 0.01f);
        });

        run.Case("按键大小：一档 10%，夹在 70%–140%，存盘可读回", () =>
        {
            var storage = new MemoryStorage();
            var preferences = new ControlLayoutPreferences(storage.Read, storage.Write);
            run.Near(1f, preferences.SizeScale, 0.001f, "默认 100%");

            preferences.NudgeSizeScale(1);
            run.Near(1.1f, preferences.SizeScale, 0.001f);
            preferences.NudgeSizeScale(-1);
            preferences.NudgeSizeScale(-1);
            run.Near(0.9f, preferences.SizeScale, 0.001f);

            for (var step = 0; step < 20; step += 1) preferences.NudgeSizeScale(1);
            run.Near(ControlLayoutPreferences.MaxSizeScale, preferences.SizeScale, 0.001f);
            for (var step = 0; step < 40; step += 1) preferences.NudgeSizeScale(-1);
            run.Near(ControlLayoutPreferences.MinSizeScale, preferences.SizeScale, 0.001f);

            preferences.SetSizeScale(0.93f);
            run.Near(0.9f, preferences.SizeScale, 0.001f, "非整档的数值对齐到最近的档位");

            preferences.SetSizeScale(1.3f);
            var reloaded = new ControlLayoutPreferences(storage.Read, storage.Write);
            run.Near(1.3f, reloaded.SizeScale, 0.001f);

            reloaded.Set("attack", 0.5f, 0.5f);
            reloaded.Reset();
            run.Near(1f, reloaded.SizeScale, 0.001f, "恢复默认连大小一起回 100%");
            run.Equal(0, reloaded.Snapshot.Count);
        });

        run.Case("按键大小：旧档没有这个字段就是 100%，坏值不牵连位置", () =>
        {
            var storage = new MemoryStorage();
            storage.Write("control-layout.json",
                "{\"version\":1,\"positions\":{\"attack\":{\"x\":0.5,\"y\":0.5}}}");
            var old = new ControlLayoutPreferences(storage.Read, storage.Write);
            run.Near(1f, old.SizeScale, 0.001f, "旧档按默认大小读");
            run.True(old.Snapshot.ContainsKey("attack"), "位置照旧生效");

            storage.Write("control-layout.json",
                "{\"version\":1,\"sizeScale\":9.5,\"positions\":{\"attack\":{\"x\":0.5,\"y\":0.5}}}");
            var broken = new ControlLayoutPreferences(storage.Read, storage.Write);
            run.Near(ControlLayoutPreferences.MaxSizeScale, broken.SizeScale, 0.001f);
            run.True(broken.Snapshot.ContainsKey("attack"), "位置不受大小字段影响");
        });

        run.Case("状态栏成员：当前操控者左边一位、下面一位，人数不足时依次占位", () =>
        {
            var player = new StatusHudPanelBox(98f, 104f, 5.6f, 7.43f, 5.6f, 6.5f);
            var member = new StatusHudPanelBox(87f, 92f, 6.61f, 6.57f, 3.3f, 6.57f);
            const float width = 960f, height = 640f, hudScale = 1.2f;
            var scale = hudScale * StatusHudLayout.MaxMemberScale;
            var playerVisibleLeft = width - (98f - 5.6f - 5.6f) * hudScale;
            var playerVisibleTop = 7.43f * hudScale;
            var playerVisibleBottom = playerVisibleTop + (104f - 7.43f - 6.5f) * hudScale;

            var empty = StatusHudLayout.ArrangeMembers(
                width, height, hudScale, player, member, 0, []);
            run.Equal(0, empty.Count, "0 人时不占位");

            var one = StatusHudLayout.ArrangeMembers(
                width, height, hudScale, player, member, 1, []);
            run.Equal(1, one.Count);
            run.Near(scale, one[0].Scale, 0.001f, "有空位时停在 80% 上限");
            run.Near(playerVisibleLeft - StatusHudLayout.MemberGap * hudScale,
                one[0].X + (87f - 3.3f) * one[0].Scale, 0.01f, "第一位贴在操控者头像左边");
            run.Near(playerVisibleTop, one[0].Y + 6.57f * one[0].Scale, 0.01f, "可见顶边与操控者头像对齐");

            var two = StatusHudLayout.ArrangeMembers(
                width, height, hudScale, player, member, 2, []);
            run.Equal(2, two.Count);
            run.Near(width, two[1].X + (87f - 3.3f) * two[1].Scale, 0.01f, "第二位可见右边贴齐屏幕右边");
            run.Near(playerVisibleBottom + StatusHudLayout.PlayerGap * hudScale,
                two[1].Y + 6.57f * two[1].Scale, 0.01f, "第二位放在操控者头像下方");
            run.True(two[1].Y > two[0].Y + 92f * two[0].Scale * 0.5f, "下面一位落在另一行");
        });

        run.Case("状态栏成员：默认 960×640 下避开右下角技能键与换组键", () =>
        {
            const float width = 960f, height = 640f, hudScale = 1.2f;
            var player = new StatusHudPanelBox(98f, 104f, 5.6f, 7.43f, 5.6f, 6.5f);
            var member = new StatusHudPanelBox(87f, 92f,6.61f, 6.57f, 3.3f, 6.57f);
            var placements = ControlLayoutResolver.Resolve(new ControlViewport(width, height, 0f, 0f, 0f, 0f));
            var obstacles = placements
                .Select(pair => (pair.Key, Rect: new UiRect(
                    pair.Value.X - pair.Value.Width / 2f, pair.Value.Y - pair.Value.Height / 2f,
                    pair.Value.Width, pair.Value.Height)))
                .ToArray();
            var arranged = StatusHudLayout.ArrangeMembers(
                width, height, hudScale, player, member, 2,
                obstacles.Select(item => item.Rect).ToArray());

            run.Equal(2, arranged.Count);
            run.True(arranged.All(p => p.Scale <= hudScale * StatusHudLayout.MaxMemberScale + 0.001f), "不超过 80% 上限");
            run.True(arranged.All(p => p.Scale >= hudScale * StatusHudLayout.MinMemberScale - 0.001f), "不低于 20% 下限");
            foreach (var (placement, index) in arranged.Select((value, index) => (value, index)))
            {
                var card = placement.Bounds(87f, 92f);
                foreach (var (key, obstacle) in obstacles)
                {
                    var overlap = card.X < obstacle.X + obstacle.Width - 0.01f &&
                        card.X + card.Width > obstacle.X + 0.01f &&
                        card.Y < obstacle.Y + obstacle.Height - 0.01f &&
                        card.Y + card.Height > obstacle.Y + 0.01f;
                    run.True(!overlap, $"第 {index + 1} 张成员卡不压住 {key}");
                }
                run.True(card.X >= 0f && card.Y >= 0f, "不出左上边界");
                run.True(card.X + card.Width - 3.3f * placement.Scale <= width + 0.01f, "可见右边不出右边界");
            }
        });

        run.Case("状态栏成员：宽屏按放大后的按键区一起收紧，障碍铺满时退回最小档", () =>
        {
            const float width = 1280f, height = 640f;
            var hudScale = MathF.Min(width / 800f, height / 480f);
            var player = new StatusHudPanelBox(98f, 104f, 5.6f, 7.43f, 5.6f, 6.5f);
            var member = new StatusHudPanelBox(87f, 92f, 6.61f, 6.57f, 3.3f, 6.57f);
            var placements = ControlLayoutResolver.Resolve(new ControlViewport(width, height, 0f, 0f, 0f, 0f));
            var obstacles = placements.Values
                .Select(p => new UiRect(p.X - p.Width / 2f, p.Y - p.Height / 2f, p.Width, p.Height))
                .ToArray();
            var arranged = StatusHudLayout.ArrangeMembers(
                width, height, hudScale, player, member, 2, obstacles);

            foreach (var placement in arranged)
            {
                var card = placement.Bounds(87f, 92f);
                var blocked = obstacles.Any(obstacle =>
                    card.X < obstacle.X + obstacle.Width - 0.01f &&
                    card.X + card.Width > obstacle.X + 0.01f &&
                    card.Y < obstacle.Y + obstacle.Height - 0.01f &&
                    card.Y + card.Height > obstacle.Y + 0.01f);
                run.True(!blocked, "1280 宽屏下成员卡仍不压住按键");
                run.True(placement.Scale <= hudScale * StatusHudLayout.MaxMemberScale + 0.001f);
            }

            var wall = new UiRect(0f, 0f, width, height);
            var squeezed = StatusHudLayout.ArrangeMembers(
                width, height, hudScale, player, member, 2, [wall]);
            run.True(squeezed.All(p => p.Scale >= hudScale * StatusHudLayout.MinMemberScale - 0.001f), "再挤也不低于最小档");
        });
    }
}
