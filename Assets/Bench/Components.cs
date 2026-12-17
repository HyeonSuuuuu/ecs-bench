using Unity.Entities;

namespace Bench
{
    /// <summary>맞는 쪽(대상)의 체력.</summary>
    public struct Health : IComponentData { public int Value; }

    /// <summary>때리는 쪽. 매 프레임 Target에 Damage만큼 피해를 보낸다.</summary>
    public struct Attacker : IComponentData { public Entity Target; public int Damage; }

    /// <summary>요청 엔티티 하나가 싣는 피해 요청.</summary>
    public struct DamageRequest : IComponentData { public Entity Target; public int Amount; }

    /// <summary>대상 엔티티의 받은 편지함에 쌓이는 피해.</summary>
    public struct DamageEvent : IBufferElementData { public int Amount; }

    /// <summary>이번 프레임에 맞았는지 켜고 끄는 표시.</summary>
    public struct Hit : IComponentData, IEnableableComponent { }

    /// <summary>큐·스트림에 넣는 피해 한 건.</summary>
    public struct Damage { public Entity Target; public int Amount; }
}
