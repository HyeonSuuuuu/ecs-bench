using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;

namespace Bench
{
    /// <summary>시스템 안에서 단계별 시간을 재는 초시계.</summary>
    public static class Lap
    {
        static readonly Stopwatch Watch = new Stopwatch();
        public static readonly List<(string phase, double ms)> Current = new List<(string, double)>();

        public static void Begin()
        {
            Current.Clear();
            Watch.Restart();
        }

        public static void Mark(string phase)
        {
            Current.Add((phase, Watch.Elapsed.TotalMilliseconds));
            Watch.Restart();
        }
    }

    /// <summary>방법마다 월드를 만들고 같은 피해 상황을 반복해 재서 JSON으로 돌려준다.</summary>
    public static class Runner
    {
        enum Target { Plain, WithBuffer, WithHit }

        struct Method
        {
            public string Key;
            public Target Target;
            public Func<World, SystemHandle> Create;
        }

        static readonly Method[] Methods =
        {
            new Method { Key = "direct", Target = Target.Plain, Create = w => w.CreateSystem<DirectCallSystem>() },
            new Method { Key = "request", Target = Target.Plain, Create = w => w.CreateSystem<RequestEntitySystem>() },
            new Method { Key = "buffer", Target = Target.WithBuffer, Create = w => w.CreateSystem<TargetBufferSystem>() },
            new Method { Key = "queue", Target = Target.Plain, Create = w => w.CreateSystem<NativeQueueSystem>() },
            new Method { Key = "stream", Target = Target.Plain, Create = w => w.CreateSystem<NativeStreamSystem>() },
            new Method { Key = "map", Target = Target.Plain, Create = w => w.CreateSystem<AggregateMapSystem>() },
            new Method { Key = "enable", Target = Target.WithHit, Create = w => w.CreateSystem<EnableableSystem>() },
        };

        public static string Run(int[] sizes, int targetCount, int warmup, int iterations)
        {
            var sb = new StringBuilder();
            var inv = CultureInfo.InvariantCulture;
            sb.Append("{\"env\":{");
            sb.Append($"\"editor\":{(Application.isEditor ? "true" : "false")},");
            sb.Append($"\"unity\":\"{Application.unityVersion}\",");
            sb.Append($"\"cpu\":\"{SystemInfo.processorType.Trim()}\",");
            sb.Append($"\"cores\":{SystemInfo.processorCount},");
            sb.Append($"\"workers\":{JobsUtility.JobWorkerCount},");
            sb.Append($"\"targets\":{targetCount},\"warmup\":{warmup},\"iterations\":{iterations},");
#if ENABLE_IL2CPP
            sb.Append("\"backend\":\"IL2CPP\",");
#else
            sb.Append("\"backend\":\"Mono\",");
#endif
#if ENABLE_UNITY_COLLECTIONS_CHECKS
            sb.Append("\"safetyChecks\":true");
#else
            sb.Append("\"safetyChecks\":false");
#endif
            sb.Append("},\"results\":[");

            bool first = true;
            foreach (var method in Methods)
            {
                foreach (var n in sizes)
                {
                    var row = Measure(method, n, targetCount, warmup, iterations);
                    if (!first)
                        sb.Append(',');
                    first = false;
                    sb.Append($"{{\"method\":\"{method.Key}\",\"n\":{n},\"ok\":{(row.ok ? "true" : "false")},");
                    sb.Append($"\"total\":{row.total.ToString("0.0000", inv)},\"min\":{row.min.ToString("0.0000", inv)},\"phases\":[");
                    sb.Append(string.Join(",", row.phases.Select(p => $"{{\"name\":\"{p.phase}\",\"ms\":{p.ms.ToString("0.0000", inv)}}}")));
                    sb.Append("]}");
                    UnityEngine.Debug.Log($"[Bench] {method.Key} n={n} total={row.total:0.000}ms ok={row.ok}");
                }
            }
            sb.Append("],\"sync\":{");
            Calibrate(SyncSize, targetCount, 2.0);
            sb.Append($"\"n\":{SyncSize},\"spin\":{Busy.Spin},\"rows\":[");
            first = true;
            foreach (var busyOnHealth in new[] { true, false })
            {
                foreach (var pipeline in new[] { "direct", "request", "queue" })
                {
                    var r = MeasureSync(pipeline, busyOnHealth, SyncSize, targetCount, warmup, iterations);
                    if (!first)
                        sb.Append(',');
                    first = false;
                    sb.Append($"{{\"pipeline\":\"{pipeline}\",\"busy\":\"{(busyOnHealth ? "health" : "other")}\",");
                    sb.Append($"\"ok\":{(r.ok ? "true" : "false")},\"blocked\":{r.blocked.ToString("0.0000", inv)},\"busyAlone\":{r.busyAlone.ToString("0.0000", inv)}}}");
                    UnityEngine.Debug.Log($"[Bench] sync {pipeline} busy={(busyOnHealth ? "health" : "other")} blocked={r.blocked:0.000}ms busy={r.busyAlone:0.000}ms ok={r.ok}");
                }
            }
            sb.Append("]}}");
            return sb.ToString();
        }

        public static readonly int[] OwnSizes = { 100, 1_000, 10_000, 100_000 };

        /// <summary>주인 없음(모두 Hp를 씀)과 주인 있음(각자 자기 것만, Hp는 주인 하나)을 같은 일로 잰다.</summary>
        public static string RunOwnership(int warmup, int iterations)
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.Append($"{{\"env\":{{\"editor\":{(Application.isEditor ? "true" : "false")},\"cpu\":\"{SystemInfo.processorType.Trim()}\",");
            sb.Append($"\"cores\":{SystemInfo.processorCount},\"workers\":{JobsUtility.JobWorkerCount},\"spin\":{Own.Spin},");
#if ENABLE_IL2CPP
            sb.Append("\"backend\":\"IL2CPP\"},\"rows\":[");
#else
            sb.Append("\"backend\":\"Mono\"},\"rows\":[");
#endif
            bool first = true;
            foreach (var parallel in new[] { true, false })
            {
                foreach (var n in OwnSizes)
                {
                    foreach (var owned in new[] { false, true })
                    {
                        Own.Parallel = parallel;
                        var (total, sched, chunks) = MeasureOwnership(owned, n, warmup, iterations);
                        if (!first)
                            sb.Append(',');
                        first = false;
                        sb.Append($"{{\"owned\":{(owned ? "true" : "false")},\"parallel\":{(parallel ? "true" : "false")},\"n\":{n},\"chunks\":{chunks},");
                        sb.Append($"\"total\":{total.ToString("0.0000", inv)},\"schedule\":{sched.ToString("0.0000", inv)}}}");
                        UnityEngine.Debug.Log($"[Bench] owner parallel={parallel} n={n} owned={owned} total={total:0.000}ms chunks={chunks}");
                    }
                }
            }
            sb.Append("]}");
            return sb.ToString();
        }

        static (double total, double schedule, int chunks) MeasureOwnership(bool owned, int n, int warmup, int iterations)
        {
            using var world = new World($"Bench owner {owned} {n}");
            var em = world.EntityManager;
            var type = em.CreateArchetype(typeof(Hp), typeof(Position), typeof(Power), typeof(Mana), typeof(Stamina),
                typeof(MoveHurt), typeof(AttackHurt), typeof(RegenHurt), typeof(HungerHurt));
            var entities = em.CreateEntity(type, n, Allocator.Temp);
            var rng = new Unity.Mathematics.Random(99);
            foreach (var e in entities)
            {
                em.SetComponentData(e, new Hp { Value = 1000f });
                em.SetComponentData(e, new Position { Value = rng.NextFloat() });
                em.SetComponentData(e, new Power { Value = rng.NextFloat() });
                em.SetComponentData(e, new Mana { Value = rng.NextFloat() });
                em.SetComponentData(e, new Stamina { Value = rng.NextFloat() });
            }
            int chunks = em.CreateEntityQuery(typeof(Hp)).CalculateChunkCountWithoutFiltering();
            var systems = owned
                ? new[]
                {
                    world.CreateSystem<MoveOwnSystem>(), world.CreateSystem<AttackOwnSystem>(),
                    world.CreateSystem<RegenOwnSystem>(), world.CreateSystem<HungerOwnSystem>(),
                    world.CreateSystem<HpOwnerSystem>(),
                }
                : new[]
                {
                    world.CreateSystem<MoveSharedSystem>(), world.CreateSystem<AttackSharedSystem>(),
                    world.CreateSystem<RegenSharedSystem>(), world.CreateSystem<HungerSharedSystem>(),
                };
            var totals = new List<double>();
            var scheds = new List<double>();
            for (int i = 0; i < warmup + iterations; i++)
            {
                var sw = Stopwatch.StartNew();
                foreach (var s in systems)
                    s.Update(world.Unmanaged);
                double sched = sw.Elapsed.TotalMilliseconds;
                em.CompleteAllTrackedJobs();
                double total = sw.Elapsed.TotalMilliseconds;
                if (i < warmup)
                    continue;
                totals.Add(total);
                scheds.Add(sched);
            }
            return (Median(totals), Median(scheds), chunks);
        }

        public const int SyncSize = 1_000;

        static World CreateSyncWorld(int n, int targetCount, out long expected)
        {
            var world = new World("Bench sync");
            var em = world.EntityManager;
            var rng = new Unity.Mathematics.Random(777);
            var targets = em.CreateEntity(em.CreateArchetype(typeof(Health)), targetCount, Allocator.Temp);
            foreach (var t in targets)
                em.SetComponentData(t, new Health { Value = 1_000_000 });
            var others = em.CreateEntity(em.CreateArchetype(typeof(Other)), targetCount, Allocator.Temp);
            foreach (var o in others)
                em.SetComponentData(o, new Other { Value = rng.NextFloat() });
            var attackers = em.CreateEntity(em.CreateArchetype(typeof(Attacker)), n, Allocator.Temp);
            expected = 0;
            foreach (var a in attackers)
            {
                int damage = rng.NextInt(1, 6);
                em.SetComponentData(a, new Attacker { Target = targets[rng.NextInt(targetCount)], Damage = damage });
                expected += damage;
            }
            return world;
        }

        /// <summary>바쁜 잡 하나가 목표 시간쯤 걸리도록 Spin을 맞춘다.</summary>
        static void Calibrate(int n, int targetCount, double targetMs)
        {
            using var world = CreateSyncWorld(n, targetCount, out _);
            var busy = world.CreateSystem<BusyHealthSystem>();
            Busy.Spin = 64;
            for (int round = 0; round < 3; round++)
            {
                var times = new List<double>();
                for (int i = 0; i < 8; i++)
                {
                    var sw = Stopwatch.StartNew();
                    busy.Update(world.Unmanaged);
                    world.EntityManager.CompleteAllTrackedJobs();
                    times.Add(sw.Elapsed.TotalMilliseconds);
                }
                double ms = Median(times);
                Busy.Spin = Math.Max(1, (int)(Busy.Spin * targetMs / ms));
            }
        }

        static (bool ok, double blocked, double busyAlone) MeasureSync(
            string pipeline, bool busyOnHealth, int n, int targetCount, int warmup, int iterations)
        {
            using var world = CreateSyncWorld(n, targetCount, out long expected);
            var em = world.EntityManager;
            var busy = busyOnHealth ? world.CreateSystem<BusyHealthSystem>() : world.CreateSystem<BusyOtherSystem>();
            var systems = pipeline switch
            {
                "direct" => new[] { world.CreateSystem<DirectCallSystem>() },
                "request" => new[] { world.CreateSystem<RequestSendSystem>(), world.CreateSystem<RequestApplySystem>() },
                _ => new[] { world.CreateSystem<QueueChainSystem>() },
            };
            var healthQuery = em.CreateEntityQuery(typeof(Health));
            bool ok = true;
            var blocked = new List<double>();
            var alone = new List<double>();
            for (int i = 0; i < warmup + iterations; i++)
            {
                var sw = Stopwatch.StartNew();
                busy.Update(world.Unmanaged);
                em.CompleteAllTrackedJobs();
                double busyMs = sw.Elapsed.TotalMilliseconds;

                long before = SumHealth(healthQuery);
                busy.Update(world.Unmanaged);
                sw.Restart();
                foreach (var s in systems)
                    s.Update(world.Unmanaged);
                double blockedMs = sw.Elapsed.TotalMilliseconds;
                em.CompleteAllTrackedJobs();
                long after = SumHealth(healthQuery);
                if (before - after != expected)
                    ok = false;
                if (i < warmup)
                    continue;
                blocked.Add(blockedMs);
                alone.Add(busyMs);
            }
            return (ok, Median(blocked), Median(alone));
        }

        static (bool ok, double total, double min, List<(string phase, double ms)> phases) Measure(
            Method method, int n, int targetCount, int warmup, int iterations)
        {
            using var world = new World($"Bench {method.Key} {n}");
            var em = world.EntityManager;
            var rng = new Unity.Mathematics.Random(12345);

            var targetTypes = new List<ComponentType> { typeof(Health) };
            if (method.Target == Target.WithBuffer)
                targetTypes.Add(typeof(DamageEvent));
            if (method.Target == Target.WithHit)
                targetTypes.Add(typeof(Hit));
            var targets = em.CreateEntity(em.CreateArchetype(targetTypes.ToArray()), targetCount, Allocator.Temp);
            foreach (var t in targets)
            {
                em.SetComponentData(t, new Health { Value = 1_000_000 });
                if (method.Target == Target.WithHit)
                    em.SetComponentEnabled<Hit>(t, false);
            }

            var attackers = em.CreateEntity(em.CreateArchetype(typeof(Attacker)), n, Allocator.Temp);
            long expected = 0;
            var hitTargets = new HashSet<Entity>();
            foreach (var a in attackers)
            {
                var target = targets[rng.NextInt(targetCount)];
                int damage = rng.NextInt(1, 6);
                em.SetComponentData(a, new Attacker { Target = target, Damage = damage });
                expected += damage;
                hitTargets.Add(target);
            }
            if (method.Target == Target.WithHit)
                expected = hitTargets.Count;

            var healthQuery = em.CreateEntityQuery(typeof(Health));
            var system = method.Create(world);
            bool ok = true;
            var totals = new List<double>();
            var perPhase = new Dictionary<string, List<double>>();
            var order = new List<string>();

            for (int i = 0; i < warmup + iterations; i++)
            {
                long before = SumHealth(healthQuery);
                system.Update(world.Unmanaged);
                long after = SumHealth(healthQuery);
                if (before - after != expected)
                    ok = false;
                if (i < warmup)
                    continue;

                double sum = 0;
                foreach (var (phase, ms) in Lap.Current)
                {
                    if (!perPhase.TryGetValue(phase, out var list))
                    {
                        perPhase[phase] = list = new List<double>();
                        order.Add(phase);
                    }
                    list.Add(ms);
                    sum += ms;
                }
                totals.Add(sum);
            }

            var phases = order.Select(p => (p, Median(perPhase[p]))).ToList();
            return (ok, Median(totals), totals.Min(), phases);
        }

        static long SumHealth(EntityQuery query)
        {
            var all = query.ToComponentDataArray<Health>(Allocator.Temp);
            long sum = 0;
            foreach (var h in all)
                sum += h.Value;
            all.Dispose();
            return sum;
        }

        static double Median(List<double> values)
        {
            var sorted = values.OrderBy(v => v).ToList();
            int mid = sorted.Count / 2;
            return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2;
        }

        /// <summary>명령줄에서 -name 다음 값을 찾는다.</summary>
        public static string Arg(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (args[i] == name)
                    return args[i + 1];
            return null;
        }

        public static readonly int[] Sizes = { 10, 100, 1_000, 10_000, 100_000 };
        public const int Targets = 1_000;
        public const int Warmup = 5;
        public const int Iterations = 31;
    }

#if !UNITY_EDITOR
    /// <summary>빌드한 플레이어에서 측정을 돌리고 결과 파일을 쓴 뒤 끈다.</summary>
    static class PlayerEntry
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Run()
        {
            var path = Runner.Arg("-benchOut") ?? "bench-player.json";
            System.IO.File.WriteAllText(path, Runner.Arg("-mode") == "owner"
                ? Runner.RunOwnership(Runner.Warmup, Runner.Iterations)
                : Runner.Run(Runner.Sizes, Runner.Targets, Runner.Warmup, Runner.Iterations));
            Application.Quit(0);
        }
    }
#endif
}
