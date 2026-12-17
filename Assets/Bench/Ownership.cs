using Unity.Burst;
using Unity.Entities;
using Unity.Jobs;

namespace Bench
{
    public struct Hp : IComponentData { public float Value; }
    public struct Position : IComponentData { public float Value; }
    public struct Power : IComponentData { public float Value; }
    public struct Mana : IComponentData { public float Value; }
    public struct Stamina : IComponentData { public float Value; }
    public struct MoveHurt : IComponentData { public float Value; }
    public struct AttackHurt : IComponentData { public float Value; }
    public struct RegenHurt : IComponentData { public float Value; }
    public struct HungerHurt : IComponentData { public float Value; }

    /// <summary>주인 실험 설정: 엔티티마다 하는 일의 양과 병렬 여부.</summary>
    public static class Own
    {
        public static int Spin = 16;
        public static bool Parallel = true;
    }

    // ───────────── 주인 없음: 네 시스템이 모두 Hp를 직접 고친다 ─────────────

    [BurstCompile(CompileSynchronously = true)]
    public partial struct MoveSharedJob : IJobEntity
    {
        public int Spin;
        void Execute(ref Position p, ref Hp hp) { p.Value = Busy.Burn(p.Value, Spin); hp.Value -= p.Value * 0.001f; }
    }

    [BurstCompile(CompileSynchronously = true)]
    public partial struct AttackSharedJob : IJobEntity
    {
        public int Spin;
        void Execute(ref Power p, ref Hp hp) { p.Value = Busy.Burn(p.Value, Spin); hp.Value -= p.Value * 0.001f; }
    }

    [BurstCompile(CompileSynchronously = true)]
    public partial struct RegenSharedJob : IJobEntity
    {
        public int Spin;
        void Execute(ref Mana m, ref Hp hp) { m.Value = Busy.Burn(m.Value, Spin); hp.Value -= m.Value * 0.001f; }
    }

    [BurstCompile(CompileSynchronously = true)]
    public partial struct HungerSharedJob : IJobEntity
    {
        public int Spin;
        void Execute(ref Stamina s, ref Hp hp) { s.Value = Busy.Burn(s.Value, Spin); hp.Value -= s.Value * 0.001f; }
    }

    [DisableAutoCreation]
    public partial struct MoveSharedSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            var job = new MoveSharedJob { Spin = Own.Spin };
            state.Dependency = Own.Parallel ? job.ScheduleParallel(state.Dependency) : job.Schedule(state.Dependency);
        }
    }

    [DisableAutoCreation]
    public partial struct AttackSharedSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            var job = new AttackSharedJob { Spin = Own.Spin };
            state.Dependency = Own.Parallel ? job.ScheduleParallel(state.Dependency) : job.Schedule(state.Dependency);
        }
    }

    [DisableAutoCreation]
    public partial struct RegenSharedSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            var job = new RegenSharedJob { Spin = Own.Spin };
            state.Dependency = Own.Parallel ? job.ScheduleParallel(state.Dependency) : job.Schedule(state.Dependency);
        }
    }

    [DisableAutoCreation]
    public partial struct HungerSharedSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            var job = new HungerSharedJob { Spin = Own.Spin };
            state.Dependency = Own.Parallel ? job.ScheduleParallel(state.Dependency) : job.Schedule(state.Dependency);
        }
    }

    // ───────────── 주인 있음: 네 시스템은 자기 것만 쓰고, Hp는 주인 시스템 하나가 반영 ─────────────

    [BurstCompile(CompileSynchronously = true)]
    public partial struct MoveOwnJob : IJobEntity
    {
        public int Spin;
        void Execute(ref Position p, ref MoveHurt hurt, in Hp hp) { p.Value = Busy.Burn(p.Value, Spin); hurt.Value = p.Value * 0.001f; }
    }

    [BurstCompile(CompileSynchronously = true)]
    public partial struct AttackOwnJob : IJobEntity
    {
        public int Spin;
        void Execute(ref Power p, ref AttackHurt hurt, in Hp hp) { p.Value = Busy.Burn(p.Value, Spin); hurt.Value = p.Value * 0.001f; }
    }

    [BurstCompile(CompileSynchronously = true)]
    public partial struct RegenOwnJob : IJobEntity
    {
        public int Spin;
        void Execute(ref Mana m, ref RegenHurt hurt, in Hp hp) { m.Value = Busy.Burn(m.Value, Spin); hurt.Value = m.Value * 0.001f; }
    }

    [BurstCompile(CompileSynchronously = true)]
    public partial struct HungerOwnJob : IJobEntity
    {
        public int Spin;
        void Execute(ref Stamina s, ref HungerHurt hurt, in Hp hp) { s.Value = Busy.Burn(s.Value, Spin); hurt.Value = s.Value * 0.001f; }
    }

    [BurstCompile(CompileSynchronously = true)]
    public partial struct ApplyHpJob : IJobEntity
    {
        void Execute(ref Hp hp, in MoveHurt a, in AttackHurt b, in RegenHurt c, in HungerHurt d)
        {
            hp.Value -= a.Value + b.Value + c.Value + d.Value;
        }
    }

    [DisableAutoCreation]
    public partial struct MoveOwnSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            var job = new MoveOwnJob { Spin = Own.Spin };
            state.Dependency = Own.Parallel ? job.ScheduleParallel(state.Dependency) : job.Schedule(state.Dependency);
        }
    }

    [DisableAutoCreation]
    public partial struct AttackOwnSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            var job = new AttackOwnJob { Spin = Own.Spin };
            state.Dependency = Own.Parallel ? job.ScheduleParallel(state.Dependency) : job.Schedule(state.Dependency);
        }
    }

    [DisableAutoCreation]
    public partial struct RegenOwnSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            var job = new RegenOwnJob { Spin = Own.Spin };
            state.Dependency = Own.Parallel ? job.ScheduleParallel(state.Dependency) : job.Schedule(state.Dependency);
        }
    }

    [DisableAutoCreation]
    public partial struct HungerOwnSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            var job = new HungerOwnJob { Spin = Own.Spin };
            state.Dependency = Own.Parallel ? job.ScheduleParallel(state.Dependency) : job.Schedule(state.Dependency);
        }
    }

    [DisableAutoCreation]
    public partial struct HpOwnerSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            var job = new ApplyHpJob();
            state.Dependency = Own.Parallel ? job.ScheduleParallel(state.Dependency) : job.Schedule(state.Dependency);
        }
    }
}
