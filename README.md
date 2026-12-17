# ecs-bench

Unity ECS에서 **한 시스템이 다른 시스템의 데이터를 바꾸는 방법**을 같은 상황으로 실측한 벤치예요.

- Unity 6000.6.0f1, Entities 6.6 (기본 내장 패키지만 사용)
- 결과 페이지: `site/index.html`을 브라우저로 열면 돼요.

## 무엇을 쟀나

| 실험 | 내용 | 코드 |
|---|---|---|
| 방법 일곱 가지 | 때리는 엔티티 N개(10~10만)가 대상 1,000개 중 하나에 피해를 보냄. 지금 Ops 방식(EntityManager 바로 호출), 요청 엔티티, 대상 버퍼, NativeQueue, NativeStream, 해시맵 합치기, Enableable | `Assets/Bench/Methods.cs` |
| 다른 잡이 돌 때 | 약 2ms짜리 잡을 걸어 둔 채 메인 스레드가 얼마나 기다리는지 (체력을 읽는 잡 / 상관없는 잡) | `Assets/Bench/Sync.cs` |
| 주인 정하기 | 시스템 4개가 모두 Hp를 고칠 때 vs 각자 자기 컴포넌트만 쓰고 Hp 주인 하나가 반영할 때 | `Assets/Bench/Ownership.cs` |

측정기는 `Assets/Bench/Runner.cs`예요. 매 반복마다 체력 합이 맞는지 확인해요.

## 결과 요약 (IL2CPP 릴리스, Ryzen 9 9950X3D, 워커 15개)

- 1천 건까지는 어떤 방법이든 0.1ms 아래.
- 10만 건: NativeQueue 0.54ms, NativeStream 0.55ms, 대상 버퍼 1.47ms, 해시맵 1.62ms, Enableable 2.28ms, 지금 방식 3.30ms, 요청 엔티티 3.82ms (이 중 ECB 재생 2.7ms가 메인 스레드).
- 다른 잡이 돌 때: 지금 방식은 그 잡이 같은 컴포넌트를 읽으면 기다림(2.0ms). 요청 엔티티는 ECB 재생이 구조 변경이라 상관없는 잡까지 기다림(2.0ms). 큐는 안 기다림(10µs 아래).
- 주인 정하기: 잡 하나가 코어를 다 못 채울 때만 빨라짐. 병렬 잡은 1천 개에서 2.1배, 10만 개에선 같음. 잡 하나씩 도는 경우는 최대 4배.

데스크톱 한 대 결과라 모바일에선 숫자가 커져요. 방법 사이 순서와 늘어나는 모양을 보는 용도예요.

## 다시 재기

Unity 경로는 각자 설치 위치로 바꿔요.

```sh
UNITY="C:/Program Files/Unity/Hub/Editor/6000.6.0f1/Editor/Unity.exe"

# 에디터에서 재기 (안전 검사 켜짐)
"$UNITY" -batchmode -quit -nographics -projectPath . \
  -executeMethod Bench.Editor.BenchEditor.RunInEditor -benchOut results/bench-editor.json

# IL2CPP 릴리스 플레이어 빌드 (Mono는 -backend mono)
"$UNITY" -batchmode -quit -nographics -projectPath . \
  -executeMethod Bench.Editor.BenchEditor.BuildPlayer -backend il2cpp -buildOut Build/Bench.exe

# 플레이어에서 재기: 방법 비교 + 기다림 실험
Build/Bench.exe -batchmode -nographics -benchOut results/bench-player-r1.json

# 플레이어에서 재기: 주인 정하기 실험
Build/Bench.exe -batchmode -nographics -mode owner -benchOut results/owner-player-r1.json
```

`results/`의 `bench-player-r*.json`, `owner-player-r*.json`은 여러 번 돌린 결과를 넣으면 페이지가 중앙값을 써요.

## 결과 페이지 다시 만들기

```sh
python site/snippets.py Assets/Bench/Methods.cs site/snippets.json   # 예제 코드 조각
python site/build.py .                                               # site/index.html
```

페이지 글은 `site/texts.json`, 모양은 `site/template.html`이에요.
