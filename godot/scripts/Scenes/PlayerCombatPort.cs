using System;
using System.Collections.Generic;
using InotiaStory.Domain.Combat;
using InotiaStory.Domain.World;

namespace InotiaStory.Scenes;
/// <summary>
/// 主角看到的战斗世界。对应原版 <c>world-combat.createPartyController</c> 里给
/// <c>new CombatController(id, attack, port)</c> 的那份端口——它把「控制器要问的事」
/// 翻译成场景里的走位、地形与表现，控制器本身只管节奏与目标选取。
/// </summary>
public sealed class PlayerCombatPort(WorldScene scene) : ICombatPort
{
    public Combatant? Actor(string id) => scene.FindCombatant(id);

    public IReadOnlyList<Combatant> Candidates() => scene.AllCombatants();

    /// <summary>剧情演出期间世界冻结，动作也不推进（原版 <c>runtime.paused</c>）。</summary>
    public bool IsPaused() => scene.CombatRuntime.Paused;

    /// <summary>即时生命仍为正；已经倒下（或正在等死亡收尾）的不算活。</summary>
    public bool IsAlive(string id) => scene.IsCombatantAlive(id);

    /// <summary>
    /// 出手前换普攻（原版 <c>selectBasicAttack</c>）：双持与战栗的狂气在这里决定这一次打哪套动作。
    /// </summary>
    public BasicAttackSelection SelectBasicAttack(ResolvedBasicAttack normal) =>
        scene.SelectPlayerBasicAttack(normal);

    /// <summary>主角自己的冷却视图（原版 <c>port.cooldowns</c>）。</summary>
    public IActorCooldownPort Cooldowns => scene.CooldownsFor(WorldScene.PlayerCombatId);

    /// <summary>技能音效（原版动作帧回调里的 <c>audio.playerSkill</c>）。</summary>
    public void SkillSounded(SkillPlayback skill) => scene.NoticeSkillSound(skill);

    /// <summary>治疗选人：主角一方的候选池（原版 <c>healCandidates</c>）。</summary>
    public IReadOnlyList<HealSlot> HealCandidates() => scene.HealCandidatesFor();

    /// <summary>固定三队伍槽（原版 <c>partyBuffSlots</c>）；队伍成员还没有世界实体，只有主角一槽。</summary>
    public IReadOnlyList<PartyBuffSlot?>? PartySlots() => scene.PartyBuffSlots();

    /// <summary>治疗评分（原版 <c>healScoreFor</c>）。</summary>
    public int? HealScore(string id) => scene.HealScoreFor(id);

    /// <summary>
    /// 手动技能的起手资格（原版 <c>canSelectSkill</c>）：生命门槛严格大于、
    /// 需要活动召唤的必须有召唤、要求副手盾的要真装了盾。
    /// </summary>
    public bool CanSelectSkill(SkillPlayback skill)
    {
        var action = skill.Action;
        var maxHealth = scene.ResourceCapacityOf(WorldScene.PlayerCombatId, "maxHealth");
        var health = scene.PlayerHealth;
        // 严格大于：等于门槛不可起手。也要求自己的生命上限缓存有效。
        if (action.MinHealthRatePerThousand is { } gate && !(maxHealth > 0) ||
            action.MinHealthRatePerThousand is { } gateValue &&
            health <= (int)Math.Truncate(maxHealth * (double)gateValue / 1000))
            return false;

        // 原版条件 37：没有自己的活动召唤就不能起手，判定放在扣蓝与冷却之前。
        if (action.RequiresActiveSummon && !scene.ActiveSummonsOf(WorldScene.PlayerCombatId)) return false;

        if (action.RequiredOffhand != "shield") return true;
        return scene.PlayerHasOffhandShield;
    }

    /// <summary>这门技能的法力消耗（原版 <c>port.manaCost</c>）：基础值经施法者的两条减耗属性。</summary>
    public int? ManaCost(SkillPlayback skill)
    {
        var ranks = scene.SkillCatalog.Skills.GetValueOrDefault(skill.Id)?.Ranks;
        if (ranks is null) return skill.ManaCost;
        var level = skill.Level ?? 1;
        foreach (var rank in ranks)
        {
            if (rank.Level != level) continue;
            return CombatResources.CalculateManaCost(rank.ManaCost,
                scene.AttributeOf(WorldScene.PlayerCombatId, "manaCostRate"),
                scene.AttributeOf(WorldScene.PlayerCombatId, "manaCostReductionRate"));
        }

        return null;
    }

    public bool CanSpendMana(int cost) => scene.IsInvincible(WorldScene.PlayerCombatId) || scene.PlayerMana >= cost;

    public bool SpendMana(int cost) => scene.IsInvincible(WorldScene.PlayerCombatId) || scene.SpendPlayerMana(cost);

    /// <summary>狙击这类被动的射程加成（原版 <c>actorAttribute(id,'attackRangeBonusUnits')</c>）。</summary>
    public int RangeBonusUnits(string id) => scene.AttributeOf(id, "attackRangeBonusUnits");

    public string Facing() => scene.PlayerFacing;

    /// <summary>追近：原版是 <c>movement.toward</c>——每帧朝目标直线走一步，不寻路。</summary>
    public void MoveToward(Vec2 position) => scene.ApproachCombatTarget(position);

    public void Stop() => scene.StopCombatApproach();

    /// <summary>整盒能否站住；原版用当前角色的碰撞盒去问通行表。</summary>
    public bool CanStand(Vec2 position, string? clearanceActorId = null) =>
        scene.CanPlayerStandAt(position);

    /// <summary>可达性：走位用同一套 A* 搜索，能搜到路就算可达。</summary>
    public bool? CanReach(Vec2 position) => scene.CanPlayerReach(position);

    public Rect? NavigationBounds() => scene.MapBounds;

    public void Face(string direction) => scene.FacePlayer(direction);

    public void Relocate(Vec2 position, string? clearanceActorId = null) => scene.PlacePlayer(position);

    /// <summary>
    /// 开始播一个动作。原版在这一层顺手把攻速塞进动作（<c>getAttackSpeedRate</c>），
    /// 并由 <c>runtime.play</c> 按逻辑帧推进。这里同样交给运行时排期。
    /// </summary>
    public Action Play(CombatAction action, Action<int> frame, Action complete) =>
        scene.PlayCombatAction(action, frame, complete);

    /// <summary>
    /// 一帧的动作内容派发：交给 <c>CombatActionDispatcher</c>（挥击、投射物、命中、
    /// 屏幕特效、召唤都在里面）。原版同样包在一层命中结算作用域里。
    /// </summary>
    public void Frame(
        CombatAction action,
        int index,
        Action<string, string?> contact,
        SkillUnitsReady unitsReady,
        Action? areaContact = null) =>
        scene.DispatchCombatFrame(action, index, contact, unitsReady, areaContact);

    /// <summary>一次命中：谁打谁、用哪只手。结算与表现都在场景里。</summary>
    /// <summary>
    /// 一次命中回调（原版 <c>attackContact</c> 的分流）：带技能 id 的命中已经由单元执行器
    /// 结算过伤害，这里只做接战通知；不带的是普攻，走完整结算链。
    /// </summary>
    public void Contact(AttackContact contact)
    {
        if (contact.SkillId is not null)
        {
            scene.NotifySkillContact(contact);
            return;
        }

        scene.SettlePlayerContact(contact.TargetId, contact.Hand);
    }

    /// <summary>范围普攻的接触（原版 <c>basicAreaContact</c>）：以自身为中心收集敌人逐个结算。</summary>
    public void AreaContact(BasicAreaContact contact) => scene.SettleAreaContact(contact);

    /// <summary>一个技能单元落到一个目标身上的结算（原版 <c>skillUnit</c>）。</summary>
    public SkillUnitOutcome Unit(SkillUnitHit hit) => scene.SkillUnit(hit);

    /// <summary>单元数值公式准备（原版 <c>prepareSkillUnit</c>）。</summary>
    public PreparedDamage? PrepareUnit(SkillUnitStart start) => scene.PrepareSkillUnit(start);

    /// <summary>一次单元序列包进同一个命中结算作用域（原版 <c>runUnitSequence</c>）。</summary>
    public void RunUnitSequence(Action work) => scene.RunInHitResolution(work);

    /// <summary>每个单元的结果回来一次：画数字、冲击与出声（原版 <c>showUnitFeedback</c>）。</summary>
    public void UnitFeedback(SkillUnitHit hit, SkillUnitOutcome outcome, SkillEffectCue cue) =>
        scene.ShowUnitFeedback(hit, outcome, cue);

    /// <summary>停止动作时撤掉表现层残留（原版 <c>clearEffects</c>）。</summary>
    public void ClearEffects() => scene.ClearPlayerActionVisuals();
}
