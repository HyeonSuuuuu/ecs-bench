using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace Bench
{
    /// <summary>체력과 상관없는 다른 데이터.</summary>
    public struct Other : IComponentData { public float Value; }

    /// <summary>바쁜 잡이 엔티티마다 도는 횟수.</summary>
    public static class Busy
    {
        public static int Spin = 64;

        public static float Burn(float x, int spin)
        {
            for (int i = 0; i < spin; i++)
                x = math.sin(x) * 0.5f + 1f;
            return x;
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    public partial struct SlowReadHealthJob : IJobEntity
    {
        public int Spin;
        [NativeDisableContainerSafetyRestriction] public NativeReference<float> Sink;

        void Execute(in Health health) => Sink.Value += Busy.Burn(health.Value, Spin);
    }

    [BurstCompile(CompileSynchronously = true)]
    public partial struct SlowReadOtherJob : IJobEntity
    {
        public int Spin;
        [NativeDisableContainerSafetyRestriction] public NativeReference<float> Sink;

        void Execute(in Other other) => Sink.Value += Busy.Burn(other.Value, Spin);
    }

    /// <summary>체력을 읽는 오래 걸리는 잡을 걸어 두고 기다리지 않는다.</summary>
    [DisableAutoCreation]
    public partial struct BusyHealthSystem : ISystem
    {
        NativeReference<float> _sink;

        public void OnCreate(ref SystemState state) => _sink = new NativeReference<float>(Allocator.Persistent);

        public void OnDestroy(ref SystemState state) => _sink.Dispose();

        public void OnUpdate(ref SystemState state)
        {
            state.Dependency = new SlowReadHealthJob { Spin = Busy.Spin, Sink = _sink }.Schedule(state.Dependency);
        }
    }

    /// <summary>체력과 상관없는 데이터를 읽는 오래 걸리는 잡을 걸어 두고 기다리지 않는다.</summary>
    [DisableAutoCreation]
    public partial struct BusyOtherSystem : ISystem
    {
        NativeReference<float> _sink;

        public void OnCreate(ref SystemState state) => _sink = new NativeReference<float>(Allocator.Persistent);

        public void OnDestroy(ref SystemState state) => _sink.Dispose();

        public void OnUpdate(ref SystemState state)
        {
            state.Dependency = new SlowReadOtherJob { Spin = Busy.Spin, Sink = _sink }.Schedule(state.Dependency);
        }
    }

    /// <summary>요청 엔티티를 만들고 ECB를 재생한다. 재생이 구조 변경이라 도는 잡을 모두 기다린다.</summary>
    [DisableAutoCreation]
    public partial struct RequestSendSystem : ISystem
    {
        EntityArchetype _requestType;

        public void OnCreate(ref SystemState state)
        {
            _requestType = state.EntityManager.CreateArchetype(typeof(DamageRequest));
        }

        public void OnUpdate(ref SystemState state)
        {
            var commands = new EntityCommandBuffer(Allocator.TempJob);
            state.Dependency = new SendRequestJob { Commands = commands.AsParallelWriter(), RequestType = _requestType }
                .ScheduleParallel(state.Dependency);
            state.Dependency.Complete();
            commands.Playback(state.EntityManager);
            commands.Dispose();
        }
    }

    /// <summary>요청을 꺼내 지우고, 적용 잡은 걸어 두기만 한다.</summary>
    [DisableAutoCreation]
    public partial struct RequestApplySystem : ISystem
    {
        EntityQuery _requests;

        public void OnCreate(ref SystemState state)
        {
            _requests = SystemAPI.QueryBuilder().WithAll<DamageRequest>().Build();
        }

        public void OnUpdate(ref SystemState state)
        {
            var requests = _requests.ToComponentDataArray<DamageRequest>(Allocator.TempJob);
            state.EntityManager.DestroyEntity(_requests);
            state.Dependency = new ApplyRequestsJob { Requests = requests, Health = SystemAPI.GetComponentLookup<Health>() }
                .Schedule(state.Dependency);
            requests.Dispose(state.Dependency);
        }
    }

    /// <summary>큐에 넣고 꺼내는 잡을 이어 걸기만 하고 기다리지 않는다.</summary>
    [DisableAutoCreation]
    public partial struct QueueChainSystem : ISystem
    {
        NativeQueue<Damage> _queue;

        public void OnCreate(ref SystemState state) => _queue = new NativeQueue<Damage>(Allocator.Persistent);

        public void OnDestroy(ref SystemState state) => _queue.Dispose();

        public void OnUpdate(ref SystemState state)
        {
            state.Dependency = new SendToQueueJob { Queue = _queue.AsParallelWriter() }.ScheduleParallel(state.Dependency);
            state.Dependency = new ApplyQueueJob { Queue = _queue, Health = SystemAPI.GetComponentLookup<Health>() }
                .Schedule(state.Dependency);
        }
    }
}
