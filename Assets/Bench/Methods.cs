using Unity.Burst;
using Unity.Burst.Intrinsics;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;

namespace Bench
{
    // ───────────── 0. 지금 Ops 방식: 메인 스레드에서 바로 고친다 ─────────────

    /// <summary>지금 프로젝트 Ops처럼 EntityManager로 대상 체력을 바로 고친다.</summary>
    public static class DamageOps
    {
        public static void Hit(EntityManager em, Entity target, int amount)
        {
            var health = em.GetComponentData<Health>(target);
            health.Value -= amount;
            em.SetComponentData(target, health);
        }
    }

    [DisableAutoCreation]
    public partial struct DirectCallSystem : ISystem
    {
        EntityQuery _attackers;

        public void OnCreate(ref SystemState state)
        {
            _attackers = SystemAPI.QueryBuilder().WithAll<Attacker>().Build();
        }

        public void OnUpdate(ref SystemState state)
        {
            Lap.Begin();
            var attackers = _attackers.ToComponentDataArray<Attacker>(Allocator.Temp);
            foreach (var a in attackers)
                DamageOps.Hit(state.EntityManager, a.Target, a.Damage);
            Lap.Mark("메인 스레드에서 하나씩");
        }
    }

    // ───────────── 1. 요청 엔티티 ─────────────

    [BurstCompile(CompileSynchronously = true)]
    public partial struct SendRequestJob : IJobEntity
    {
        public EntityCommandBuffer.ParallelWriter Commands;
        public EntityArchetype RequestType;

        void Execute([ChunkIndexInQuery] int key, in Attacker attacker)
        {
            var request = Commands.CreateEntity(key, RequestType);
            Commands.SetComponent(key, request, new DamageRequest { Target = attacker.Target, Amount = attacker.Damage });
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    public struct ApplyRequestsJob : IJob
    {
        [ReadOnly] public NativeArray<DamageRequest> Requests;
        public ComponentLookup<Health> Health;

        public void Execute()
        {
            foreach (var r in Requests)
                Health.GetRefRW(r.Target).ValueRW.Value -= r.Amount;
        }
    }

    [DisableAutoCreation]
    public partial struct RequestEntitySystem : ISystem
    {
        EntityArchetype _requestType;
        EntityQuery _requests;

        public void OnCreate(ref SystemState state)
        {
            _requestType = state.EntityManager.CreateArchetype(typeof(DamageRequest));
            _requests = SystemAPI.QueryBuilder().WithAll<DamageRequest>().Build();
        }

        public void OnUpdate(ref SystemState state)
        {
            Lap.Begin();
            var commands = new EntityCommandBuffer(Allocator.TempJob);
            state.Dependency = new SendRequestJob { Commands = commands.AsParallelWriter(), RequestType = _requestType }
                .ScheduleParallel(state.Dependency);
            state.Dependency.Complete();
            Lap.Mark("보내기 (병렬 잡)");

            commands.Playback(state.EntityManager);
            commands.Dispose();
            Lap.Mark("ECB 재생 (메인)");

            var requests = _requests.ToComponentDataArray<DamageRequest>(Allocator.TempJob);
            state.EntityManager.DestroyEntity(_requests);
            Lap.Mark("꺼내고 지우기 (메인)");

            state.Dependency = new ApplyRequestsJob { Requests = requests, Health = SystemAPI.GetComponentLookup<Health>() }
                .Schedule(state.Dependency);
            state.Dependency.Complete();
            requests.Dispose();
            Lap.Mark("적용 (잡 1개)");
        }
    }

    // ───────────── 2. 대상의 버퍼에 쌓기 ─────────────

    [BurstCompile(CompileSynchronously = true)]
    public partial struct SendToBufferJob : IJobEntity
    {
        public EntityCommandBuffer.ParallelWriter Commands;

        void Execute([ChunkIndexInQuery] int key, in Attacker attacker)
        {
            Commands.AppendToBuffer(key, attacker.Target, new DamageEvent { Amount = attacker.Damage });
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    public partial struct ApplyBufferJob : IJobEntity
    {
        void Execute(ref Health health, DynamicBuffer<DamageEvent> events)
        {
            foreach (var e in events)
                health.Value -= e.Amount;
            events.Clear();
        }
    }

    [DisableAutoCreation]
    public partial struct TargetBufferSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            Lap.Begin();
            var commands = new EntityCommandBuffer(Allocator.TempJob);
            state.Dependency = new SendToBufferJob { Commands = commands.AsParallelWriter() }.ScheduleParallel(state.Dependency);
            state.Dependency.Complete();
            Lap.Mark("보내기 (병렬 잡)");

            commands.Playback(state.EntityManager);
            commands.Dispose();
            Lap.Mark("ECB 재생 (메인)");

            state.Dependency = new ApplyBufferJob().ScheduleParallel(state.Dependency);
            state.Dependency.Complete();
            Lap.Mark("적용 (병렬 잡)");
        }
    }

    // ───────────── 3a. NativeQueue (MPSC) ─────────────

    [BurstCompile(CompileSynchronously = true)]
    public partial struct SendToQueueJob : IJobEntity
    {
        public NativeQueue<Damage>.ParallelWriter Queue;

        void Execute(in Attacker attacker)
        {
            Queue.Enqueue(new Damage { Target = attacker.Target, Amount = attacker.Damage });
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    public struct ApplyQueueJob : IJob
    {
        public NativeQueue<Damage> Queue;
        public ComponentLookup<Health> Health;

        public void Execute()
        {
            while (Queue.TryDequeue(out var d))
                Health.GetRefRW(d.Target).ValueRW.Value -= d.Amount;
        }
    }

    [DisableAutoCreation]
    public partial struct NativeQueueSystem : ISystem
    {
        NativeQueue<Damage> _queue;

        public void OnCreate(ref SystemState state) => _queue = new NativeQueue<Damage>(Allocator.Persistent);

        public void OnDestroy(ref SystemState state) => _queue.Dispose();

        public void OnUpdate(ref SystemState state)
        {
            Lap.Begin();
            state.Dependency = new SendToQueueJob { Queue = _queue.AsParallelWriter() }.ScheduleParallel(state.Dependency);
            state.Dependency.Complete();
            Lap.Mark("보내기 (병렬 잡)");

            state.Dependency = new ApplyQueueJob { Queue = _queue, Health = SystemAPI.GetComponentLookup<Health>() }
                .Schedule(state.Dependency);
            state.Dependency.Complete();
            Lap.Mark("적용 (잡 1개)");
        }
    }

    // ───────────── 3b. NativeStream (칸마다 생산자 하나) ─────────────

    [BurstCompile(CompileSynchronously = true)]
    public struct SendToStreamJob : IJobChunk
    {
        [ReadOnly] public ComponentTypeHandle<Attacker> AttackerType;
        public NativeStream.Writer Stream;

        public void Execute(in ArchetypeChunk chunk, int unfilteredChunkIndex, bool useEnabledMask, in v128 chunkEnabledMask)
        {
            var attackers = chunk.GetNativeArray(ref AttackerType);
            Stream.BeginForEachIndex(unfilteredChunkIndex);
            for (int i = 0; i < chunk.Count; i++)
                Stream.Write(new Damage { Target = attackers[i].Target, Amount = attackers[i].Damage });
            Stream.EndForEachIndex();
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    public struct ApplyStreamJob : IJob
    {
        public NativeStream.Reader Stream;
        public ComponentLookup<Health> Health;

        public void Execute()
        {
            for (int i = 0; i < Stream.ForEachCount; i++)
            {
                int count = Stream.BeginForEachIndex(i);
                for (int j = 0; j < count; j++)
                {
                    var d = Stream.Read<Damage>();
                    Health.GetRefRW(d.Target).ValueRW.Value -= d.Amount;
                }
                Stream.EndForEachIndex();
            }
        }
    }

    [DisableAutoCreation]
    public partial struct NativeStreamSystem : ISystem
    {
        EntityQuery _attackers;

        public void OnCreate(ref SystemState state)
        {
            _attackers = SystemAPI.QueryBuilder().WithAll<Attacker>().Build();
        }

        public void OnUpdate(ref SystemState state)
        {
            Lap.Begin();
            var stream = new NativeStream(_attackers.CalculateChunkCountWithoutFiltering(), Allocator.TempJob);
            state.Dependency = new SendToStreamJob
            {
                AttackerType = SystemAPI.GetComponentTypeHandle<Attacker>(true),
                Stream = stream.AsWriter(),
            }.ScheduleParallel(_attackers, state.Dependency);
            state.Dependency.Complete();
            Lap.Mark("보내기 (병렬 잡)");

            state.Dependency = new ApplyStreamJob { Stream = stream.AsReader(), Health = SystemAPI.GetComponentLookup<Health>() }
                .Schedule(state.Dependency);
            state.Dependency.Complete();
            stream.Dispose();
            Lap.Mark("적용 (잡 1개)");
        }
    }

    // ───────────── 4. 대상별로 모아 합치기 (해시맵) ─────────────

    [BurstCompile(CompileSynchronously = true)]
    public partial struct SendToMapJob : IJobEntity
    {
        public NativeParallelMultiHashMap<Entity, int>.ParallelWriter Map;

        void Execute(in Attacker attacker)
        {
            Map.Add(attacker.Target, attacker.Damage);
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    public partial struct ApplyMapJob : IJobEntity
    {
        [ReadOnly] public NativeParallelMultiHashMap<Entity, int> Map;

        void Execute(Entity entity, ref Health health)
        {
            if (!Map.TryGetFirstValue(entity, out var amount, out var it))
                return;
            do health.Value -= amount;
            while (Map.TryGetNextValue(out amount, ref it));
        }
    }

    [DisableAutoCreation]
    public partial struct AggregateMapSystem : ISystem
    {
        NativeParallelMultiHashMap<Entity, int> _map;
        EntityQuery _attackers;

        public void OnCreate(ref SystemState state)
        {
            _map = new NativeParallelMultiHashMap<Entity, int>(1024, Allocator.Persistent);
            _attackers = SystemAPI.QueryBuilder().WithAll<Attacker>().Build();
        }

        public void OnDestroy(ref SystemState state) => _map.Dispose();

        public void OnUpdate(ref SystemState state)
        {
            Lap.Begin();
            _map.Clear();
            int count = _attackers.CalculateEntityCount();
            if (_map.Capacity < count)
                _map.Capacity = count;
            state.Dependency = new SendToMapJob { Map = _map.AsParallelWriter() }.ScheduleParallel(state.Dependency);
            state.Dependency.Complete();
            Lap.Mark("모으기 (병렬 잡)");

            state.Dependency = new ApplyMapJob { Map = _map }.ScheduleParallel(state.Dependency);
            state.Dependency.Complete();
            Lap.Mark("적용 (병렬 잡)");
        }
    }

    // ───────────── 5. 켜고 끄는 컴포넌트 ─────────────

    [BurstCompile(CompileSynchronously = true)]
    public partial struct MarkHitJob : IJobEntity
    {
        [NativeDisableParallelForRestriction] public ComponentLookup<Hit> Hit;

        void Execute(in Attacker attacker)
        {
            Hit.SetComponentEnabled(attacker.Target, true);
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    public partial struct ApplyHitJob : IJobEntity
    {
        void Execute(ref Health health, EnabledRefRW<Hit> hit)
        {
            if (!hit.ValueRO)
                return;
            health.Value -= 1;
            hit.ValueRW = false;
        }
    }

    [DisableAutoCreation]
    public partial struct EnableableSystem : ISystem
    {
        public void OnUpdate(ref SystemState state)
        {
            Lap.Begin();
            state.Dependency = new MarkHitJob { Hit = SystemAPI.GetComponentLookup<Hit>() }.ScheduleParallel(state.Dependency);
            state.Dependency.Complete();
            Lap.Mark("표시 켜기 (병렬 잡)");

            state.Dependency = new ApplyHitJob().ScheduleParallel(state.Dependency);
            state.Dependency.Complete();
            Lap.Mark("적용 (병렬 잡)");
        }
    }
}
