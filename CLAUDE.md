# L4DLike — 개발 인수인계 문서

Left 4 Dead 2 스타일 협동 좀비 슈터. **3인칭 + HD2Like 식 무기 드래그 관성**(총구가 크로스헤어를 늦게 따라감)이 핵심 조작감이다.
**온라인 4인 협동 (Netcode for GameObjects, 호스트 권한 = L4D 식 리슨 서버)**, 빈자리는 AI 생존자 봇. 모든 그래픽은 프리미티브(그레이박스)이며, 씬/프리팹/데이터는 **에디터 빌더 코드가 생성**한다.

- 시작일: 2026-09-29 · 참고 프로젝트: `C:\Users\MS\HD2Like` (드래그 원형: `WeaponController.FollowTarget`)
- git: 브랜치 `feat/l4d-campaign` (커밋 형식 `type(scope): 한국어 설명`). 커밋/푸시는 사용자가 요청할 때만

---

## 1. 작업 규칙 (사용자 선호)

- **한국어**로 소통한다.
- 기능을 구현할 때마다 **먼저 계획을 짧게 브리핑하고 바로 실행**한다 (승인 대기 불필요). 끝나면 검증 결과를 보고한다.
- UI 폰트는 **Freesentation(프리젠테이션)**. `Assets/_L4D/Fonts/`에 4Regular / 6SemiBold / 8ExtraBold 가 복사돼 있고 `GameDatabase`로 참조한다. (원본: `C:\Users\MS\AppData\Local\Microsoft\Windows\Fonts\Freesentation-*.ttf`)
- 변경은 가능하면 **Unity 에서 직접 플레이 검증**(아래 브릿지)하고 스크린샷으로 확인한다.

## 2. 환경

| 항목 | 값 |
|---|---|
| Unity | 6000.6.0f1, URP (PC_RPAsset), **Input System 전용** (`activeInputHandler=1`) |
| 패키지 | AI Navigation 2.0.14, uGUI 2.x (TMP 미사용 → 레거시 `UI.Text`), **Netcode for GameObjects 2.13.3** (+ Unity Transport 2.6) · Cinemachine 없음 |
| 네임스페이스 | 런타임 `L4D`, 에디터 `L4D.EditorTools` |
| Unity 6.6 API 주의 | `FindFirstObjectByType` → `FindAnyObjectByType`, `DEVELOPMENT_BUILD` → `DEBUG`, `Rigidbody.linearVelocity/linearDamping` |

## 3. 실행 방법

- 씬: `L4D_Menu.unity` (메인 메뉴, 빌드 순서 0) / `L4D_Chapter1~5.unity` (캠페인, 1~5) / `L4D_Main.unity` (테스트 야드: 사격장·표적·무기 테이블)
- **멀티플레이**: 메뉴에서 닉네임 → `호스트 시작`(챕터 선택) 또는 `참가`(IP:포트, 기본 7777/UDP). 최대 4명, 빈 슬롯은 봇, 중간 참가 시 봇 슬롯 인계, 나가면 봇으로 복귀. 게임 중 **F10 = 나가기**(호스트가 나가면 모두 메뉴로)
- **에디터에서 챕터를 바로 Play** 하면 `NetBootstrap` 이 자동으로 호스트를 시작한다 (혼자 테스트 = 호스트 + 봇 3). 에디터를 클라이언트로 쓰려면 메뉴 씬에서 Play 후 참가
- 빌드 명령줄: `-l4dhost [-l4dchapter n]` | `-l4dclient <ip>` | `-l4dport <n>` | `-l4dname <닉네임>` (메뉴를 건너뛰고 바로 시작)
- 메뉴 `L4DLike/`
  - `Build Campaign (All Chapters)` · `Build Chapter/1~5` · `Build Test Yard` · `Build Menu Scene` — 씬을 **통째로 재생성** (수동 편집 내용은 사라짐). 챕터 빌드는 흐름 경로 전 구간의 NavMesh 연결을 검증해 `[L4D] Chapter N route: OK/FAIL` 로그를, 저장 후 in-scene NetworkObject 해시를 검사해 `[L4D] <씬>: in-scene NetworkObject N개 해시 OK` 를 남긴다 (Build Campaign 은 메뉴 씬까지)
  - `Build Player (Windows Dev)` — `Builds/Windows/L4DLike.exe` 개발 빌드 (DevTools·PlayerBridge 포함, 첫 빌드 ~4분, 이후 ~15초). 멀티 테스트의 두 번째 클라이언트
  - `Setup Project` — 레이어/충돌 매트릭스/`runInBackground`/오디오 실제 보이스 64
  - `Reset Weapon Stats` — 무기 에셋을 코드 프리셋으로 덮어씀
  - `Build Sounds` — 모든 효과음/음악을 다시 합성 (~13초). 씬 빌드는 없는 WAV 만 합성하므로 **레시피를 고쳤으면 이 메뉴**

| 입력 | 동작 |
|---|---|
| WASD / Shift / Ctrl / Space | 이동 / 스프린트(전방향) / 앉기 / 점프 |
| LMB / RMB / R | 사격 / 숄더 조준 / 재장전 |
| F (또는 휠클릭) | 밀치기 — 좀비 경직, 헌터를 밀쳐 구출, 스모커에 끌려가는 팀원을 밀쳐 구출 |
| E | 줍기·문·버튼 / 홀드: 소생(5초) — **홀드 중 이동하면 팀원을 끌고 간다**(배틀필드식, 웅크린 채 느리게) |
| 1 / 2 / 4 / 5 · Q · 휠 | 주무기 / 권총 / 구급상자 / 진통제 · 직전 무기 · 순환 |
| 아이템 들고 LMB / RMB 홀드 | 자신에게 사용 / 앞의 팀원에게 사용(진통제는 전달) |
| T | 손전등 켜기/끄기 (봇은 리더를 따라 켬) |
| Esc / F10 | 커서 잠금 토글 / 세션 나가기 |

## 4. 폴더 구조

```
Assets/_L4D/
  Scripts/
    Net/         Net(권한/시각 헬퍼), NetBehaviour(베이스), NetSession(접속·슬롯), NetBootstrap(NetworkManager 보장·자동 호스트),
                 NetEvents+NetFx(서버→모두 토스트/소리/이펙트/스팅어), NetTypes(RPC/NV 구조체)
    Core/        GameInput(코드 생성 입력+가상입력), Layers, PhysicsUtil, Survivor(레지스트리+네트워크 신원), SurvivorRoster(슬롯 4명 정보),
                 TeamSpawn(시작 위치), Noise, GameDatabase(Resources), GameFlow(팀 스폰/전멸/승리/씬 전환), GameStats, Campaign(서버 전용 이월),
                 DevTools(테스트용, #if UNITY_EDITOR||DEBUG), PlayerBridge(개발 빌드 원격 제어)
    Player/      SurvivorMotor(관성 이동), ThirdPersonCamera, PlayerController, SurvivorVisual(절차 애니)
    Weapons/     WeaponData(SO)+WeaponInstance, WeaponHandler(드래그/사격/재장전/교체/밀치기), WeaponModel, ArmRig
    Combat/      DamageInfo(+IDamageable/IShoveable/Team), Health, Hitbox, SurvivorHealth, ReviveTarget, TargetDummy
    Interaction/ Interactable, Interactor, WeaponPickup, AmmoPile
    Items/       SurvivorItems(구급상자/진통제), ItemPickup
    Infected/    CommonInfected, InfectedVisual, SpecialInfected(베이스), Hunter, Boomer, Smoker, Tank, TankRock, SpecialVisual
    Director/    AIDirector, SpawnFinder, FlowPath, CarAlarm, PanicTrigger
    Level/       SaferoomDoor, SurvivorZone(베이스) → SaferoomExit / EndSaferoom / TankEventZone / HintZone / GauntletTrigger / RescueZone,
                 CrescendoGate, AlarmSwitch, FinaleController, FinaleRadio, ChapterInfo   (+ Core/Campaign: 챕터 간 이월 상태)
    UI/          HUD(크로스헤어·총구 레티클·탄약·프롬프트·토스트), SurvivorHUD(팀 패널·피격·다운·보스바·결과·접속 상태), MainMenu
    FX/          FX(파티클 풀·트레이서), ScreenEffects(URP Volume), LightFlicker
    Audio/       Sfx(효과음 보이스 풀), SoundDef, SoundBank(+SurvivorVoice), SoundIds(네트워크용 사운드 번호), MusicDirector(적응형 음악),
                 SurvivorAudio, AmbientSound, AudioListenerRig
  Editor/        L4DSceneBuilder(공용+테스트야드), Campaign/CampaignBuilder(+ .Chapter1~5), MenuSceneBuilder(메뉴 씬+플레이어 빌드),
                 NetBuildUtil(네트워크 프리팹·NetworkManager·씬 해시), LevelSnapshot(위에서 본 맵 PNG),
                 SurvivorFactory(생존자 네트워크 프리팹), WeaponFactory, InfectedFactory, SpecialFactory(+탱크 바위), L4DBuildUtil, ClaudeBridge(에디터 원격 제어)
    Audio/       Synth(DSP), SfxRecipes, MusicRecipes, AudioFactory(WAV 저장 + SoundBank/WeaponData.sounds 채움)
  Generated/     빌더 산출물 (Materials, Prefabs/{Weapons,Infected,Net}, Data/{Weapons,SoundBank}, NavMesh, Textures, Audio, L4D_PostProfile)
  Resources/L4DDatabase.asset   런타임 공용 레퍼런스 (무기·좀비 프리팹·FX 머티리얼·폰트·NetworkManager/생존자/바위/떨군 무기 프리팹·네트워크 프리팹 목록)
  Fonts/         Freesentation
Tools/Claude/    ub.sh, sync.sh, pb.sh, run_player.sh, verify/(gen.ps1, build.sh) — 에이전트용 테스트 도구 (아래 7장)
Builds/          플레이어 빌드 출력 (gitignore)
```

규칙: **MonoBehaviour 는 파일 하나에 하나, 파일명 = 클래스명** (씬 직렬화 조건). 주석은 한국어, 기존 코드 스타일을 따른다.

## 5. 네트워크 구조 (2026-10-02, NGO 2.13 호스트 권한)

**권한 분담** — 호스트가 서버를 겸한다 (전용 서버 없음, 릴레이/NAT 펀칭 없음 → 직접 IP, 외부 접속은 포트 포워딩)
| 쪽 | 하는 일 |
|---|---|
| 서버(호스트) | 감염자 AI 전부, AI 디렉터·스폰, 피해 판정/체력·다운·제압·담즙, 문·셔터·버튼·줍기·질주·피날레, 게임 흐름·씬 전환, 캠페인 이월(`Campaign` 정적 상태는 서버에만 의미), 봇 |
| 소유 클라이언트 | 자기 생존자의 이동(관성 모터 → `NetworkTransform` Owner 권한), 카메라, 총구 드래그·사격·재장전·교체, 포커스/E 입력, 아이템 입력 |
| 나머지 피어 | 복제된 상태로 표현만: 보간 위치에서 속도 역산 → 절차 애니/발소리, 복제된 단계·시각으로 자세/연출/루프 소리 |

**판단 규칙**: `Net.IsAuthority`(= 서버 또는 오프라인, NetBehaviour 의 `Auth`)에서만 게임 규칙과 Server 쓰기 NetworkVariable 을 건드린다. `Owner`(= 그 오브젝트 소유자)만 입력 기반 시뮬레이션. 클라이언트에서 씬 오브젝트가 아직 스폰 전인 몇 프레임에도 `Auth=false` 가 되도록 IsSpawned 가 아니라 매니저로 판단한다.

**시스템별 복제**
- 사격: 소유자가 로컬 히트스캔 → `ShotRpc(SendTo.NotMe)` 에 착탄 결과(점·대상 NetworkObjectId·피해·헤드샷·트레이서)를 실어 보냄 → 서버가 `TakeDamage`(피해량은 무기 최대×4 로 자름) + 소음, 다른 피어는 섬광/총성/트레이서/착탄 재현. 처치 히트마커는 복제된 체력으로 예측. **클라이언트 판정을 신뢰한다(협동 게임, 치트 방지 없음)**
- 손전등: 켜짐 상태만 소유자 쓰기 NV, 빛/렌즈/빛줄기/소리는 각 피어가 상태 변화로 재현 (중간 참가 시 딸깍 없이 현재 상태로)
- 무기: 총구 각도(`AimNet`)와 무기 상태(`LoadoutNet`: 주/보조·현재 슬롯·탄약·재장전)를 소유자 쓰기 NV 로. 원격은 모델 교체·재장전 3단 소리를 상태 변화로 재현. 지급/탄약 보충은 서버가 판단해 `GiveRpc/SetAmmoRpc/RefillRpc(SendTo.Owner)`. 원격 플레이어의 교체될 무기(드롭)는 서버가 보이는 상태로 계산해 `DroppedWeapon` 프리팹을 스폰
- 밀치기: 소유자가 원뿔 판정 → `ShoveRpc` (서버가 경직/구출/피해)
- 체력: `SurvivorHealth` 는 영구 HP + "임시 HP 값 + 서버 시각" (각 피어가 같은 감소식으로 계산, 매 프레임 전송 없음), 다운 체력도 같은 방식. 플래그/다운 횟수/담즙 끝 시각/제압자/끄는 사람/소생 진행 복제. 피격 이벤트는 `DamagedRpc`, 다운/소생/사망은 플래그 변화로 클라이언트에서도 같은 C# 이벤트를 올림 → 목소리·HUD·음악이 그대로
- 서버가 정하는 이동: 스모커 혀/끌면서 소생의 강제 속도 = `SurvivorMotor.ForcedVelocity`(서버 쓰기 NV → 소유자 적용), 끄는 쪽 웅크림 = `IsDragging` NV, 넉백 = `ImpulseRpc(Owner)`, 순간이동 = `TeleportRpc(Owner)` + `NetworkTransform.Teleport`. 끌려가는 쪽 회전은 그 소유자가 한다. 원격 플레이어를 끌 때는 왕복 지연 때문에 보정 게인 10 → 4
- 상호작용: 소유자가 포커스 계산 + E → `BeginRpc/CancelRpc` → 서버가 즉시 사용/홀드 진행(서버 거리 검사는 콜라이더 기준 포커스와 지연을 감안해 range+1.5m). 홀드 대상·시작 시각 복제 → 진행 바·팔 자세·총 집어넣기(`WeaponHandler.Holstered` 는 아이템/홀드 대상에서 계산되는 읽기 전용 값)
- 아이템: `SurvivorItems` 는 서버 권한 (소지/꺼낸 아이템/사용 대상·시작 시각). 소유자는 꺼내기/집어넣기/LMB·RMB 홀드 변화만 RPC
- 감염자: 서버 AI(클라이언트는 NavMeshAgent 끔) + `NetworkTransform`(서버, 회전 xyz). 커먼은 상태·시작/끝 시각·진입 목소리를 한 NV 로, 사망은 `DeathRpc`(피/머리 날아감/소리), 쓰러지는 몸은 서버 물리 → NT. 체격/셔츠는 NetworkObjectId 시드. 특수는 행동 단계(`NetPhase`)·경직 끝 시각·제압 대상 복제 → `Pose*`, 혀 선·구토·탱크 발소리는 각 피어. 탱크 바위는 네트워크 프리팹
- 레벨: 문 열림/잠김, 셔터 시작 시각(진행도는 서버 시각으로 계산), 버튼/무전기 사용, 줍기 남은 수(0 이면 in-scene 은 `Despawn(false)`+비활성), 차량 경보 작동 시각, 질주 상태, 피날레 단계/마감/보트 출발 시각. 영역 판정(`SurvivorZone`)은 서버, `HintZone` 만 각자 자기 생존자 기준
- 1회성 이벤트(토스트·스팅어·호드 함성·피 튀김 등): 서버 코드는 `NetFx.Toast/Sound/SoundAttached/Stinger/BloodBurst…` → 자기 화면 + `NetEvents` RPC. 사운드는 `SoundIds`(SoundDef id 정렬 번호)로 보낸다
- 디렉터 템포/패닉은 NV, 생존자별 긴장도는 `Survivor.Intensity` NV (클라이언트 음악 강도)

**세션 / 씬 흐름**
- `NetworkManager` 는 씬에 두지 않는다: `GameDatabase.networkManager` 프리팹(NetworkManager+UnityTransport+NetSession)을 `NetBootstrap` 이 생성(DontDestroyOnLoad), 네트워크 프리팹은 `NetSession.Awake` 에서 `db.networkPrefabs` 를 런타임 등록 (ForceSamePrefabs)
- 접속 승인: 닉네임 payload, 4명 초과 거부. 슬롯 배정은 서버의 `clientId → slot` (호스트 = 0, StartHost 전에 등록). 챕터가 바뀌어도 유지. NGO 는 `OnSynchronizeComplete` 가 접속 콜백보다 먼저 올 수 있어 양쪽에서 배정한다
- 생존자는 씬에 없다: `GameFlow`(in-scene NetworkObject, 서버)가 `TeamSpawn` 위치에 프리팹 4개를 스폰. **스폰 전에** 슬롯/조종자·기본 무기·이전 챕터 상태를 넣고(`WeaponHandler.PublishNow` 로 무기 NV 까지) `SpawnWithOwnership` → 스폰 메시지에 초기값이 실린다. 네트워크 씬 로드 중이면(`NetSession.PendingLoad`) 모든 클라이언트 로드 완료(`OnLoadEventCompleted`) 뒤 스폰
- `Survivor` 가 조종자에 따라 `PlayerController`(내 플레이어) / `SurvivorBot`(서버의 봇)을 켠다. PlayerController 가 켜질 때 씬의 로컬 카메라를 붙이고, HUD/SurvivorHUD/ScreenEffects/MusicDirector 는 `Survivor.Local` 을 따라간다. 프리팹은 `DontDestroyWithOwner` → 플레이어가 나가도 남아 봇으로 복귀
- 씬 전환/재시작은 `NetSession.LoadScene` → `NetworkManager.SceneManager.LoadScene(Single)` (모든 피어 함께). 클라이언트가 끊기면 메뉴로 (사유 표시)
- 봇 리더 = 가장 앞선 플레이어(`Survivor.Leader`), 순간이동 따라잡기는 어떤 플레이어에게도 안 보이는 곳

**자동 초기화 vs 씬 귀속 (매니저 생명주기)**
- 씬에 귀속(빌더가 배치, `Awake` 에서 `I = this`, 씬과 함께 사라짐): 네트워크 = `GameFlow`·`GameStats`·`NetEvents`(`[Game]`), `AIDirector`, `FinaleController`, 레벨 오브젝트(빌더가 `NetBuildUtil.PrepareScene` 으로 NetworkObject 부착) / 로컬 = `HUD`·`SurvivorHUD`·`MusicDirector`·`ThirdPersonCamera`·`ScreenEffects`·`AudioListenerRig`·`FlowPath`·`ChapterInfo`·`TeamSpawn`
- 첫 사용 시 생성(지연 싱글턴, 씬 이동 시 파괴 후 다시 생성): `FX`(`[FX]`), `Sfx`(`[Sfx]`) — 각 피어 로컬
- 순수 C#/에셋 싱글턴: `GameDatabase.I`(Resources.Load), `GameInput.I`(코드 생성 액션맵, 로컬), `Campaign`(정적 이월 상태, 서버에서만 의미), `SoundIds`
- 플레이 시작 시 자동: `NetBootstrap`(`AfterSceneLoad`: NetworkManager 프리팹 생성, 게임 씬이면 자동 호스트 / `SubsystemRegistration`: NGO 의 스폰 전 쓰기 경고 끄기), `PlayerBridge`(개발 빌드 + `-bridge`)
- `[RuntimeInitializeOnLoadMethod(SubsystemRegistration)]` 정적 초기화(아무것도 만들지 않음, 도메인 리로드를 끈 경우 대비): Survivor·CommonInfected·SpecialInfected·CarAlarm·SurvivorZone 레지스트리, Sfx·GameInput·Campaign·SoundIds 정적 값
- 에디터 전용 `[InitializeOnLoad]`: `ClaudeBridge`

**주의 (NGO)**
- NetworkBehaviour 에서 `OnDestroy` 는 `public override` + `base.OnDestroy()` (숨기면 NGO 정리가 안 됨). `IsLocalPlayer` 는 NGO 이름이라 생존자는 `IsMine` 을 쓴다
- NV 에 쓰는 구조체/enum 은 public (코드 생성). 스폰 전 NV 쓰기는 초기값으로 실리는 의도된 사용
- 코드로 만든 씬의 in-scene NetworkObject 는 저장 전 GlobalObjectId 가 없다 → 빌더가 저장 → 빌드 목록 등록 → `NetworkObject.OnValidate`(리플렉션) → 재저장. 프리팹도 저장 후 같은 처리
- 클라이언트용 RPC 는 `InvokePermission = Owner`. 스폰 안 된 오브젝트로 `NetworkObjectReference` 를 만들면 예외 → `Net.IdOf`/스폰 확인 후 사용
- 네트워크 시각(`Net.Now`)은 실시간이라 `TimeScale` 과 무관

## 6. 시스템 요약

### 스크립트 실행 순서 (각 피어 로컬)
`PlayerController/Bot.Update`(입력 채움) → `ThirdPersonCamera.LateUpdate`(50) → `AudioListenerRig`(60) → `WeaponHandler`(100, 조준·사격) → `ArmRig`(110) → `HUD`(200) → `SurvivorHUD`(210)

### 레이어 / 물리 (`Layers.cs`, `L4DBuildUtil.SetupLayers`)
- 8 Survivor · 9 Infected · 10 Debris(시체) · 11 Interactable(트리거) · 2 Ignore Raycast(이벤트 영역)
- **Survivor↔Infected 물리 충돌은 의도적으로 끔.** 좀비 무리가 CharacterController 를 밀거나 발판이 되던 문제 때문. 대신 `SurvivorMotor.ApplyBodyBlock` 이 좀비 쪽으로 향하는 속도를 깎고(바디블록), `CommonInfected.KeepOffSurvivors` 가 0.7m 거리 유지.
- Debris 는 캐릭터와 충돌 안 함. 사격 마스크 = Default|Survivor|Infected.

### 이동 / 카메라
- `SurvivorMotor`: 목표속도로 `MoveTowards` 가감속(지상 16/13 m/s², 공중 4), 달리기 5.2 / 스프린트 7.6 / 앉기 2.2, 스프린트 방향전환 드래그, 넉백 `AddImpulse`, 끌려감 `ForcedVelocity`, 누운 자세 `Prone`(캡슐 0.7m).
- 몸 회전: 평소 이동 방향, 조준 중이거나 사격 후 1.2초는 카메라 방향 (HD2Like 규칙).
  - **총-몸 각도 제한**(2026-09-30): 총(팔)은 항상 크로스헤어를 따라가므로, 몸 방향이 총구 수평 방향에서 `maxAimTwistRight` 60°(총이 몸 오른쪽) / `maxAimTwistLeft` 45°(총이 가슴 앞, 오른쪽 어깨 피벗이라 좁음)를 넘으면 몸이 따라 돈다. 정지 중엔 필요한 만큼만 돌고, 이동 방향이 한계를 넘으면 뒤쪽일수록 조준 방향으로 모아 정후진 = 조준 방향을 본 채 뒷걸음(×0.8), 옆걸음 = 오른쪽 +30°/왼쪽 −45°. 빠르게 돌려도 한계+20°(`aimTwistHardMargin`)는 강제. 스프린트/무기 꺼내는 중(총이 몸 방향으로 내려감)엔 적용하지 않는다. 치료·소생 중에도 제자리 회전.
- `ThirdPersonCamera`: 기본(거리 3.4, 어깨 0.75, FOV 65) ↔ 조준(2.1, 0.85, FOV 50) 블렌드, SphereCast 벽 충돌. 카메라와 플레이어 사이에 낀 캐릭터는 `forceRenderingOff`로 숨긴다. `GetAimPoint`는 크로스헤어가 가리키는 월드 지점을 준다.

### 무기 · 드래그 관성 (`WeaponHandler`)
- 총구 피벗(오른쪽 어깨)이 조준점을 `Mathf.SmoothDampAngle(yaw/pitch, aimSmoothTime, maxAimSpeed)`로 추종한다. 조준 중 ×0.7, 달리기 +60%, 앉기 ×0.85, 공중 ×1.4.
- **반동은 총구 각도에 직접** 더해지고 같은 드래그로 복귀한다(카메라 킥은 작게 별도).
- 탄은 **총구 방향** 히트스캔이다. 관통(감염자만), 거리 감쇠, 펠릿, 중립 대상(차량)에서는 멈춘다. 총성은 `Noise.Emit` 35m.
- HUD 중앙 점 = 카메라 조준, 원형 레티클 = 실제 총구 조준점(크기 = 탄퍼짐).
- 스프레드 = hip/aim 보간 + 연사 블룸(앉기 ×0.75, 공중 ×2). **이동으로는 퍼지지 않는다.**
- **이동 보빙**(2026-09-29 변경): 이동하면 탄퍼짐 대신 총구가 8자로 흔들린다(좌우 sinφ, 상하 sin2φ). `bobPitch` 1.4° / `bobYaw` 1.0° / `bobFrequency` 1.1Hz, 조준 ×0.5, 앉기 ×0.6, 공중 정지. 무기별 `WeaponData.moveBobScale`을 곱한다.

| 무기 | 슬롯 | 피해 | RPM | 탄창/예비 | aimSmoothTime | 특징 |
|---|---|---|---|---|---|---|
| 권총 | 보조 | 36 | 400 반자동 | 15/∞ | 0.06 | 보빙 0.7 |
| SMG | 주 | 20 | 900 | 50/650 | 0.09 | 관통 1 |
| 펌프 샷건 | 주 | 22×10 | 70 | 8/56 | 0.16 | 1발씩 장전, 경직 |
| 돌격소총 | 주 | 33 | 700 | 50/360 | 0.14 | 관통 2 |
| 헌팅 라이플 | 주 | 90 | 240 | 15/150 | 0.22 | 관통 5 |

- `WeaponData` 에셋은 **처음 생성할 때만** 프리셋을 넣는다(인스펙터 튜닝 보존). 코드 프리셋을 바꿨으면 `Reset Weapon Stats`.
- 밀치기: 2m·70° 원뿔, 쿨다운 0.6초, 4연속부터 피로 1.2초.
- **손전등** (2026-10-03, `Flashlight`): 조준 피벗 앞의 스포트라이트(30m, 52°, 따뜻한 흰색에 슬롯 색 18% 섞음)라 드래그된 총구 방향을 비춘다. 팀원 구별용으로 다른 사람 화면에는 슬롯 색 렌즈(발광)와 가산 블렌드 빛줄기 원뿔(9m, 정점 알파로 끝이 흐려짐)이 보이고, 내 화면에선 내 빛줄기를 숨긴다. 카메라가 남의 빛줄기 원뿔 안이나 축 근처(반지름+3.5m)에 들어오면 그 빛줄기를 흐려 화면이 뿌옇게 덮이지 않게 한다. 그림자는 내 손전등만(비용). 켜짐 = 소유자 쓰기 NV, 봇(서버)은 `Survivor.Leader` 의 상태를 따른다. 켜고 끌 때 딸깍(`flashlightClick`), 사망하면 꺼짐. 원뿔 메시는 런타임 생성, 빛줄기 머티리얼 `Flashlight_Beam`(URP Particles/Unlit 가산)·렌즈 `Flashlight_Lens` 는 `SurvivorFactory` 가 만든다

### 생존자 체력 (`SurvivorHealth`, L4D 규칙)
- 영구 HP 100 + 임시 HP(초당 0.27 감소). 피해는 임시 HP부터 깎인다. 아군 사격은 10%.
- HP 0 → **다운**: 다운 체력 300, 초당 3 출혈, 이동 불가, 권총만. 팀원이 E 5초 홀드로 소생 → 1 + 임시 29.
  - **끌면서 소생**(2026-10-02, `ReviveTarget`): 홀드하는 동안 소생자는 총을 집어넣고 웅크린 채(앉기 속도, 스프린트/점프 불가) 움직일 수 있고, 다운된 팀원은 1m 끈처럼 끌려온다(소생자 속도 피드포워드 + 거리 보정 → `ForcedVelocity`, 벽은 CharacterController가 막음). 소생 진행은 끄는 동안에도 계속되고 E를 떼면 그 자리에 놓는다(진행 초기화). 소생자는 팀원을 바라보고 양손으로 어깨를 잡는다(`ArmRig`), 끌려가는 쪽은 끄는 사람 반대쪽을 본다(`SurvivorHealth.DraggedBy` 동안 스스로 회전 안 함). 한 번에 한 명만 붙잡고, 제압된 팀원은 소생 불가. 홀드가 취소 없이 0.25초 끊기면 자동으로 놓는다(봇이 다른 일로 넘어간 경우). 봇은 제자리에서 소생한다.
- 두 번 다운된 뒤(`maxIncaps=2`)에는 **흑백 상태**, 다음 다운은 사망. 구급상자(5초)는 잃은 체력의 80%를 회복하고 흑백을 해제한다. 진통제는 임시 +50.
- 합계 HP < 40이면 절뚝임(×0.7), 피격 직후 0.35초 둔화(×0.8).
- 제압(`PinnedBy`)과 담즙(`BiledUntil`) 상태도 여기서 관리한다. 전원이 다운 또는 사망하면 `GameFlow`가 전멸 처리 후 6초 뒤 재시작.
- 사망/다운/제압 중엔 `Interactor.CanAct`가 false → 소생·줍기·문·버튼 모두 불가 (포커스/진행 중인 홀드도 해제). 이전엔 사망 후 관전 중에도 시체 위치에서 팀원 소생이 가능했다.

### 커먼 좀비 (`CommonInfected`)
- HP 50, 머리 ×4. 배회 → (시야 18m·110°, 근접 5m, 피격, 소음) → 추적 5.8 m/s → 공격 3뎀(예비동작 0.3초, 쿨 1.1초).
- 밀치기와 샷건으로 경직 0.9초, 사망 시 물리 쓰러짐, 고데미지 헤드샷이면 머리가 날아간다. 시체 최대 40구, 12초 후 제거. 담즙 맞은 생존자를 우선 추적.

### 특수 감염자 (`SpecialInfected` 베이스: 제압/경직/사망, `PoseCrouch/ArmsForward/ArmsUp` → `SpecialVisual`)
| 종류 | HP | 요점 |
|---|---|---|
| Hunter | 250 | ≤14m에서 0.55초 웅크림 → 포물선 도약 → 깔아뭉개기 4뎀/0.4초. 공중에서 밀치면 튕겨냄(스킷). |
| Boomer | 50 | 5.5m 부채꼴 구토 → 담즙 10초 + `AIDirector.BileMob`. 사망 시 3.5m 폭발 담즙, 구토 후 후퇴. |
| Smoker | 250 | 26m 혀(예비동작 0.8초) → 3.2 m/s로 끌어당김 → 목조르기 3뎀/0.5초. 시야 0.25초 차단, 누적 피해 50, 밀치기로 해제. |
| Tank | 3000 | 크기 1.75. 펀치 24뎀 + 넉백, 12~38m 바위 투척. 밀치기/경직 면역, 등장 중 호드 정지, 보스 바. |
머리 배율은 특수 감염자 ×2, 탱크 ×1.

### AI 디렉터 (`AIDirector`)
- 생존자별 긴장도: 받은 피해 ×0.015, 다운 +0.6, 제압 +0.35, 6m 내 처치 +0.02. 4초 뒤부터 초당 0.06씩 감소.
- 템포: `Inactive → BuildUp → (≥0.8) SustainPeak 4초 → PeakFade (<0.3) → Relax 30초 → BuildUp`
- 호드 50~80초마다 10~20마리(시야 밖 1~2곳에서 4초에 걸쳐), 배회 좀비 12마리(25~55m) 유지, 80m 이상 멀어진 좀비 회수, 동시 최대 30(+호드 10).
- 특수 감염자 25~40초마다(최대 2), 패닉 이벤트(기본 3웨이브·12초 간격), 차량 경보(총격 → 60m 소음 + 패닉).
- `SpawnFinder`: NavMesh 샘플링, 모든 생존자 머리에서 발·머리 시야 체크, 경로 도달성, `FlowPath` 전방 편향. **세이프룸(시작/도착 영역 + 1.5m) 안에는 스폰하지 않는다** (`SurvivorZone.BlocksSpawns` → `SpawnFinder.InNoSpawnZone`, 호드 지터 후 최종 위치도 `AIDirector.Spawn`에서 재검사). 이전엔 벽에 가려진 도착 세이프룸이 "앞쪽의 숨은 지점"이라 그 앞에서 스폰 후보의 82%가 세이프룸 안이었다.
- 캠페인에서는 `autoActivate=false`이고, 세이프룸을 나가면(`SaferoomExit`) 활성화된다.

### 봇 (`SurvivorBot`, 서버 전용) — 플레이어와 같은 모터/무기(드래그 포함)를 코드로 조종
우선순위: 제압됨(대기) > 다운(권총 사격) > **팀원 구출**(10m 안이면 달려가 밀치기) > 소생 > 회복(HP<40 구급상자 / <50 진통제 / 빈사 팀원 치료) > 전투+추종(대형 슬롯, 15m 이상이면 스프린트, 60m 또는 끼임 시 시야 밖 텔레포트) > 아이템 줍기(리더 12m 이내일 때만).
조준 오차 0.7m가 점점 줄고, 머리를 노릴 확률 30%, 총구 오차 3° 이내일 때만 발사한다. 사선에 서 있는 팀원이 있으면 쏘지 않는다(누운 팀원은 무시). 경로는 `NavMesh.CalculatePath` 코너 추종이다(`NavMeshPath`는 Awake에서 생성해야 함).
이름(슬롯 0~3, `SurvivorRoster`): **하진·도윤·미아·카터** — 호스트는 하진, 참가 순서대로 도윤·미아·카터를 인계. 캠페인은 전원 권총으로 시작한다(테스트 야드는 슬롯별 주무기 `TeamSpawn.startPrimary`). 팀 패널에 `이름 · 닉네임` 또는 `이름 (봇)`.

### 캠페인 "도시 탈출" 5챕터 (2026-09-30 확장, `Editor/Campaign/CampaignBuilder*.cs`, +z = 진행 방향)
공용 도구(방/경사로/게이트/버튼/조명/흐름 경로/검증)는 `CampaignBuilder.cs`, 레벨은 `CampaignBuilder.ChapterN.cs`(partial). 좌표·구역은 각 파일 머리 주석 참고.
| # | 씬 | 조명 | 흐름 (경로 길이) | 이벤트 |
|---|---|---|---|---|
| 1 무너진 거리 | L4D_Chapter1 | 밤 | 거리 A → 골목 → 안뜰 → 창고 → 거리 B (223m) | 창고 셔터 크레센도(4웨이브·40초), 거리 B 탱크 |
| 2 지하철 | L4D_Chapter2 | 밤/지하 | 광장 → 계단(0→-6) → 매표소 → 섬식 승강장(탈선 열차) → 선로 터널(-7, 붕괴) → 정비 통로 → 발전기실 → 계단(-7→0) → 출구 광장 (244m) | 비상 발전기 → 보안 셔터 45초 |
| 3 고가도로 | L4D_Chapter3 | 해 질 녘 | 톨게이트 → 고가도로(경보차 3) → 붕괴 → 비계 경사로(0→-8) → 공사장 → 거리 (285m) | 고가도로 탱크 z92~100, 견인 크레인이 트럭 잔해를 끌어냄(40초) |
| 4 쇼핑몰 | L4D_Chapter4 | 밤/실내 | 주차장(경보차 2) → 로비 → 아트리움 → 매장 6(약국·스포츠 무기) → 푸드코트 → 보안실 → 하역장 (197m) | **질주**: 아트리움 진입 시 경보 → 보안실 스위치로 끌 때까지 호드 무한, 끄면 서비스 셔터 개방 |
| 5 항구 | L4D_Chapter5 | 새벽 안개 | 부두 도로 → 컨테이너 미로(통로 A/B/C, 일부 막힘) → 부두 사무소 (272m) | **피날레**: 무전 → 호드 60초 → 탱크 → 호드 45초 → 탱크 → 구조 보트 접안 → 탑승 구역에 서 있는 전원 → 캠페인 완료 |
- **문, 셔터, 이벤트 영역은 `Level` 루트 밖**(Dynamic/Events)에 있어 NavMesh 베이크에서 제외된다. carving 장애물은 **꺼진 채 저장**되고 `SaferoomDoor`/`CrescendoGate`의 Awake가 켠다(에디터에서도 carving이 적용돼 경로 검증을 막기 때문). 플레이 시작 1~2초 뒤부터 길을 막는다.
- 지하/고가 구간: 지하 공간의 천장은 지상 건물 덩어리(바닥면 y=-1.5)가 겸한다. 고가도로 가장자리는 가드레일 + 보이지 않는 벽. 바닥 블록 사이에 0.3m 틈이 있으면 NavMesh가 끊긴다(2장에서 겪음).
- **챕터 진행** (`Campaign` 정적 상태 + `ChapterInfo`): 클리어 시 `GameFlow.End(true)` → `Campaign.CompleteChapter()`가 팀 상태(체력/임시/흑백 횟수/주무기·탄약/구급·진통제)와 누적 통계 저장 → 7초 뒤 `ChapterInfo.nextScene` 로드 → 새 챕터의 `ChapterInfo.Start`(실행 순서 1000, 기본 무기 지급 뒤)가 적용. 사망자는 50HP 권총, 다운 상태였던 생존자는 1+임시 29. 전멸하면 같은 챕터를 챕터 시작 상태로 재시작. 피날레 클리어 → "캠페인 완료"(누적 통계) → 12초 뒤 챕터 1, 상태 초기화. 에디터에서 챕터를 바로 플레이하면 이월 없이 기본 상태.
- 시작 시 제목 카드("챕터 N / 제목" 4.5초), 결과 화면: 챕터 클리어(다음 챕터 이름) / 캠페인 완료 / 전멸.
- 크레센도 장애물(`CrescendoGate`)은 `openOffset`으로 어느 방향이든 움직인다(셔터는 위, 잔해 트럭은 옆). 질주 = `GauntletTrigger`(영역) + `AlarmSwitch`(선택적으로 gate 개방), 경보 중에만 경광등(`alarmVisual`)과 경보 벨. 피날레 = `FinaleController` + `FinaleRadio` + `RescueZone`.
- 디렉터: `StartEndlessPanic`/`StopPanic`(무한 웨이브, 대기열 24 초과 시 웨이브 건너뜀, 멈추면 대기열 취소). `TriggerPanic`은 진행 중인 패닉을 **줄이지 않는다**(경보차가 질주의 무한 패닉을 3웨이브로 덮어쓰던 버그). 챕터가 갈수록 배회 좀비/상한/호드·특수 간격이 조금씩 빡빡해진다(`TuneDirector`).
- 봇은 탄퍼짐 원뿔 안에 보이는 미작동 경보차가 있으면 쏘지 않는다(`SurvivorBot.AlarmCarInLine`).
잔향 존(`ReverbZones`): 세이프룸 Room, 골목 Alley, 창고/매표소/승강장/쇼핑몰 Stoneroom, 터널 StoneCorridor, 정비 통로 SewerPipe. 드럼통 불·깜빡이는 전등에는 `AmbientSound`가 붙는다.

### 사운드 (2026-09-30 추가) — 외부 에셋 없이 전부 코드 합성
- **합성**(에디터): `Synth`(TPT SVF 필터, polyBLEP 오실레이터, 포먼트 보컬, Freeverb, 루프 이음새 처리) → `SfxRecipes`/`MusicRecipes` → `Generated/Audio/**/*.wav` 204개(시드 고정, 바뀐 파일만 씀). 재생 규칙(음량·거리·동시 재생·우선순위)은 `AudioFactory.Assign`에서 정한다.
  - 총성 = 크랙(고역 잡음) + 몸통(닫히는 로우패스 잡음) + 저역 쿵 + 기계음 → 포화 → 건물 에코 + 저역 롤링 + 리버브. 목소리 = 성문 톱니 + 포먼트 필터 (좀비는 큰 성도·기식·서브하모닉 으르렁).
  - 루프: 잡음 계열은 크로스페이드, 음악은 꼬리를 앞으로 감아 넣고(`MixWrapped`) 잔향·필터도 루프 방식(`LoopReverb`/`LoopApply`)으로 → 이음새 없음.
- **`Sfx`**(런타임, FX처럼 자동 생성): AudioSource 48개 풀. `Play(def, pos, vol, pitch, local, delay)` / `PlayAttached(def, transform, offset, …)` / `Play2D` / `Loop` → 핸들 → `Stop(handle, fade)`.
  - `SoundDef`: 변형 클립(직전과 다른 것), 피치 랜덤, min/max 거리(역거리 곡선이 max에서 0), `maxVoices`(넘으면 `stealOldest`=총성은 가장 오래된 것 끊기 / 목소리는 버림), `cooldown`, `priority`(보이스 부족 시 덜 중요한 것부터 스틸).
  - **차폐**: 0.1초마다 리스너→소리 레이캐스트(환경 레이어, 소리를 낸 오브젝트 자신은 제외) → 막히면 로우패스 1.4kHz + 볼륨 ×0.55. **먹먹함**: `SetMuffle`(다운 0.6) / `Stun`(탱크 펀치 등 20+ 피해 → 귀울림).
  - `local`(플레이어 자신의 소리) = 공간감 ×0.3, 차폐 없음. 들리지 않을 거리의 1회성 소리는 보이스를 쓰지 않는다.
- **리스너**: `AudioListenerRig`가 카메라→캐릭터 머리 75% 지점, 방향은 카메라 (카메라에는 AudioListener 없음).
- **`MusicDirector`**(2D): 앰비언스(바람·도시 웅웅·먼 비명) + 잔잔 패드 ↔ 전투(100BPM, 위협도 = 28m 내 추적 좀비/9 + 특수×0.4, 디렉터 긴장도, 패닉 시 ≥0.85, 올라갈 때 빠르고 내려갈 때 ~8초) / 탱크 테마(150BPM) / 다운 테마 + 심장박동(흑백·다운). 스팅어: 호드·패닉·헌터/부머/스모커/탱크 등장(`SpecialInfected.Start`)·승리·전멸, 최소 간격 2.5초.
- **연동 지점**: `WeaponHandler`(총성, 착탄 살/헤드샷/콘크리트/금속, 재장전 시작→60%→완료, 샷건 탄 넣기+펌프, 발사 후 펌프 `cycle`, 빈 탄창, 꺼내기, 밀치기 휙/퍽) · `SurvivorAudio`(발소리 1.4~3.2걸음/초, 착지, 신음/큰 피해/다운/사망/제압 도움 요청 반복/담즙 구역질/소생, 치료·소생 부스럭 루프. 목소리는 Low/High 두 벌 × 캐릭터별 피치: 하진 Low 1.04, 도윤 Low 0.88, 미아 High, 카터 Low 0.95) · `CommonInfected`(배회 신음 4~10초, 추적 으르렁 1.3~3초, 발견 비명, 공격, 경직, 사망+시체 쿵, 머리 날아감) · 특수 감염자(주기적 경고음, 헌터 도약 비명/덮침/할퀴기, 부머 구토/폭발, 스모커 기침/혀/끌기 루프, 탱크 포효/발소리/펀치/바위) · `AIDirector.SpawnMob`(호드가 오는 방향에서 함성) · 차량 경보 사이렌 · 세이프룸 문 삐걱/쾅 · 셔터 모터/정지 · 버튼 · 줍기 · HUD 헤드샷 틱.
- `WeaponData.sounds`(`WeaponSounds`)는 스탯과 달리 **매 빌드 덮어쓴다**.

## 7. 빌더 / 데이터 흐름
- `L4DSceneBuilder.BeginScene` → `NewScene` → `WeaponFactory.BuildAll` → `InfectedFactory.BuildAll`(+`SpecialFactory`, 감염자/바위 프리팹에 NetworkObject+NetworkTransform) → `NetBuildUtil.BuildAll`(생존자·떨군 무기 프리팹, NetworkManager 프리팹, 네트워크 프리팹 목록, 프리팹 해시) → `AudioFactory.BuildAll`(없는 WAV만 합성 + SoundBank) → 레벨 → `BakeNavMesh`(Level 자식, Default 레이어, 에셋 저장) → (캠페인) `ValidateRoute` → `BuildActors`(TeamSpawn·로컬 카메라/리스너/MusicDirector/HUD/포스트 + `[Game]`(GameFlow/GameStats/NetEvents)·AIDirector, **생존자는 배치하지 않음**) → (캠페인) `ChapterInfo` + `TuneDirector` → `SaveScene`(NetworkBehaviour 에 NetworkObject 부착 → 저장 → 빌드 목록: 메뉴, 챕터 1~5, 테스트 야드 → 해시 생성 후 재저장)
- ⚠ `EditorSceneManager.NewScene`은 방금 만든 에셋의 메모리 인스턴스를 언로드한다. **데이터 생성은 NewScene 뒤에** 해야 한다.
- 무기, 좀비, 특수 감염자의 모양은 코드(Factory)에서 정의한다. 모양이나 레벨을 바꾸려면 빌더 코드를 고치고 재빌드한다.

## 8. 에이전트용 테스트 도구 (Unity를 백그라운드에 둔 채 조작)

**ClaudeBridge** (`Assets/_L4D/Editor/ClaudeBridge.cs`): `Temp/ClaudeBridge/cmd.txt`를 폴링하고, 결과는 `result.txt`, 콘솔 로그와 컴파일 에러는 `console.log`에 남긴다.
명령은 `refresh | resolve(manifest 변경 후 패키지 재해석) | menu <경로> | play | stop | open <씬> | shot <png> | invoke <Type.Method> [인자] | status | clearlog`이다.

**PlayerBridge** (`Scripts/Core/PlayerBridge.cs`, 개발 빌드 + `-bridge <폴더>`): 같은 규약(`status | invoke | shot | clearlog | quit`)으로 빌드된 플레이어를 조작한다. `Tools/Claude/run_player.sh [인자]` 가 창 모드 1280×720 + `Temp/PlayerBridge` 로 백그라운드 실행, `Tools/Claude/pb.sh "명령"...` 으로 보낸다.

```bash
Tools/Claude/ub.sh status                                   # 명령 전송 + 결과 (여러 개 가능)
powershell -NoProfile -ExecutionPolicy Bypass -File Tools/Claude/verify/gen.ps1   # 최초 1회: 검증 csproj 생성
sh Tools/Claude/verify/build.sh                              # dotnet 컴파일 검사 (Unity 포커스 불필요)
Tools/Claude/sync.sh                                         # 정지→리프레시→컴파일 완료까지 대기
Tools/Claude/ub.sh "menu L4DLike/Build Chapter/2 지하철" play
Tools/Claude/ub.sh "open Assets/_L4D/Scenes/L4D_Chapter3.unity" "invoke L4D.EditorTools.LevelSnapshot.Capture A:/UnityProjects/L4DLike/Temp/ClaudeBridge/map3.png"
Tools/Claude/ub.sh "invoke L4D.DevTools.Report" "shot A:/UnityProjects/L4DLike/Temp/ClaudeBridge/s.png"
```

**표준 루프:** 코드 수정 → `build.sh` → `sync.sh` → (필요하면 빌더 메뉴) → `play` → `DevTools`로 가상 입력과 측정 → `shot` → Read로 이미지 확인 → `stop`

**멀티 루프:** (빌드가 낡았으면 `menu L4DLike/Build Player (Windows Dev)`) → 에디터 `open 챕터` + `play`(자동 호스트) → `run_player.sh -l4dclient 127.0.0.1 -l4dname 테스터` (~15초 뒤 슬롯 인계) → 양쪽 `invoke L4D.DevTools.NetStatus/TeamInfo` 로 비교, 클라이언트 조작은 `pb.sh`, 호스트 조작은 `ub.sh` → `pb.sh quit`. 반대로 빌드를 호스트(`-l4dhost`)로, 에디터는 `open L4D_Menu` + `play` + `invoke L4D.DevTools.Join 127.0.0.1` 로 클라이언트 쪽을 에디터에서 볼 수 있다. `sync.sh` 로 에디터 플레이가 멈추면 클라이언트는 메뉴로 돌아가므로 `pb.sh "invoke L4D.DevTools.Join 127.0.0.1"` 로 재접속

**DevTools** (`invoke L4D.DevTools.X 인자`, 인자는 문자열 하나)
- 네트워크: `NetStatus`(역할·클라이언트·RTT·조종자) · `TeamInfo`(생존자별 조종자/소유자/손전등/위치/체력/무기) · `Join ip[:port]` · `Host [챕터]` · `Leave` · `SetName 닉`
- **게임 상태를 바꾸는 명령(스폰/피해/승리/봇/디렉터 등)은 호스트에서만 효과**가 있고, 입력·카메라·`Report`·`Interactables`·`GoToInteractable 이름` 은 각자 자기 생존자 기준
- 입력: `Move x,y` · `Look dx,dy`(프레임당) · `Hold/Release/Press 액션명[,…]`(Fire, Aim, Sprint, Crouch, Jump, Reload, Interact, Shove, Slot1~5 …) · `Clear` · `SetYaw yaw,pitch` · `AimAt x,y,z`
- 상태: `Report`(aimYaw/twist = 총구 방향과 몸-총 각도차, holstered/drag, 끄는 중이면 dragDist 포함) · `Probe` · `Status` · `Zombies` · `Targets` · `Bots` · `Specials` · `Director` · `Progress` · `VisibleCommons`
- 조작: `Teleport` · `TeleportTeam`(원격 플레이어는 소유자에게 요청) · `Give pistol|smg|shotgun|rifle|hunting` · `SpawnHorde n` · `SpawnCommonAt x,y,z[,yaw]` · `KillAll` · `KillSpecials` · `Mob n` · `Panic` · `Special hunter|boomer|smoker|tank,거리` · `FaceSpecial` · `Hurt n` · `ReviveSelf` · `DownBot 이름` · `BotsActive 0|1` · `DirectorActive 0|1` · `NoFail` · `UseNearest` · `TimeScale`
- 캠페인: `Chapter n`(챕터 씬 로드, 이월 유지) · `Win`(강제 클리어 → 다음 챕터) · `Carry`(이월 상태 + 누적 통계) · `Finale` · `FinaleSkip`(현재 단계 즉시 종료) · `PathTest x,y,z`(플레이어→지점 NavMesh 경로 상태, 문이 막는지) · `SpawnScan n`(호드 조건으로 스폰 지점 n개 표본 → 세이프룸 안 개수) · `SaferoomZombies` · `Obstacles`(carving 장애물 상태) · `Progress`(문/게이트/질주/경보차/피날레/패닉)
- 맵 검증: `L4D.EditorTools.LevelSnapshot.Capture 경로.png` — 열린 씬을 위에서 렌더 + 흐름 경로 높이 범위의 NavMesh(파랑=낮음 → 노랑=높음) + 흐름 경로(빨강, 시작 초록/끝 파랑)
- 오디오: `Audio`(실제 출력 RMS/피크 + 음악 레이어 볼륨 + 재생 중 보이스와 거리·로우패스) · `AudioLog`(마지막 호출 이후 재생된 효과음 `시각:id`, 지연 재생은 `+초`) · `Sound 필드명`(예: `zombieAlert`, `voiceLow.help`) · `Stinger 필드명`(예: `stingerHorde`)
- 사운드는 귀로 확인할 수 없으므로 `AudioLog`로 이벤트 순서/타이밍을, `Audio`로 레이어·차폐를 검증하고, 파형은 파이썬(numpy/matplotlib 설치됨)으로 피크·루프 이음새·스펙트로그램을 본다.

**주의**
- `runInBackground`가 꺼져 있으면 포커스가 없을 때 플레이가 멈춘다(`Setup Project`가 켬).
- 스크립트 수정 후에는 반드시 `sync.sh`를 먼저 돌린다. 플레이 중에 핫 리로드되면 비직렬화 필드(`MaterialPropertyBlock`, 배열 등)가 null이 된다.
- 가상 입력이 켜지면(`SimActive`) 실제 키보드·마우스는 무시된다. 테스트 후 `DevTools.Clear`.
- `shot` 경로는 Windows 형식(`A:/...`)이어야 한다. `/a/...`는 저장이 실패한다.
- 플레이 시작 직후 첫 배치에서는 `Press SlotN`이 누락될 수 있다. 무기 전환은 따로 보내고 `Report`로 확인한다.
- Unity를 재시작하면 `Temp/`가 비워진다. 브릿지는 로드 시 다시 생성되지만 백그라운드 테스트 명령은 먼저 중지할 것.
- PowerShell 5.1은 BOM 없는 UTF-8을 ANSI로 읽는다. `.ps1`은 ASCII로 작성한다. Bash heredoc 안에 긴 Python을 넣으면 파싱이 깨질 수 있으니 파일로 저장해 실행한다.
- `UnityEngine.Object`에 `??`와 `?.`를 쓰지 않는다(파괴된 객체 판정 문제).
- 패키지를 추가하면 Unity 가 `Assembly-CSharp-Editor.csproj` 를 늦게 갱신한다 → `verify/gen.ps1` 은 런타임 참조를 에디터 프로젝트에도 (파일명 중복 제외) 넣는다. 패키지 변경 후 `gen.ps1` 다시 실행
- 독립 실행 플레이어 창은 포커스가 있으면 실제 키보드를 읽는다. 클라이언트 테스트 전에 `pb.sh "invoke L4D.DevTools.Move 0,0"` 으로 가상 입력을 켜 두면 실제 입력이 무시된다

## 9. 현재 상태 / 다음 할 일

**완료 (모두 플레이 검증):** 0 도구 · 1 TPS 이동/카메라 · 2 무기+드래그+이중 레티클 · 3 커먼 좀비 · 4 생존자 체력 규칙 · 5 AI 디렉터 · 6 봇 3명 · 7 특수 감염자 4종 · 8 캠페인 챕터 1 · 9 사운드 디자인(절차 합성 효과음·목소리·적응형 음악·차폐·잔향) · 10 캠페인 5챕터(챕터 진행/상태 이월, 질주·피날레) · 추가: 이동 시 스프레드 → 조준 보빙, 총-몸 각도 제한, 사망/다운 중 상호작용 차단, 끌면서 소생 · **11 온라인 4인 협동**(NGO 호스트 권한, 메뉴/접속/슬롯 인계·복귀, 모든 시스템 복제, 에디터 호스트 + 빌드 클라이언트 / 빌드 호스트 + 에디터 클라이언트로 검증: 이동·사격 피해·사망·다운/끌기 소생 양방향·헌터 제압/밀치기 구출·무기 줍기/드롭·챕터 전환 이월·중간 참가·퇴장 봇 복귀·90초 부하 무오류)

**다음 후보 (미구현):** Unity Relay/Lobby(포트 포워딩 없이 인터넷 접속), 호스트 이전, 서버 측 사격 검증/지연 보상, 대역폭 최적화(좀비 NT 틱 조절) · 투척무기(파이프폭탄 삐삐음이 좀비를 끌어당김, 화염병, 담즙병) · 근접무기 · Witch(울음소리 경고)/Charger/Jockey/Spitter · 메인/일시정지 메뉴, 옵션(감도, **효과음/음악 볼륨**), 난이도 · 좀비 풀링 · 실제 모델/애니메이션(+실제 녹음 사운드로 교체: `AudioFactory.Assign`의 클립만 바꾸면 됨) · 챕터 선택 메뉴 · 두 번째 캠페인 · (필요 시) Netcode 멀티

**수정 예정 버그 (보고됨, 아직 안 고침)**
- **[네트워크] 줍기 아이템이 클라이언트에서 사라지지 않음** (2026-10-02 보고: 호스트가 진통제를 가져갔는데 클라이언트 화면엔 그대로 남음)
  - 추정 원인: 수량이 0 이 되면 `Net.Despawn` 이 in-scene 오브젝트를 `Despawn(false)` + 서버에서만 `SetActive(false)` 한다. NGO 는 클라이언트에서 디스폰만 하고 비활성화하지 않으며(`OnDespawnNonAuthorityObject`, DestroyGameObject=false), 같은 프레임에 디스폰돼 `_remaining = 0` NV 변경도 전달되지 않는다 → 클라이언트엔 보이고 프롬프트도 뜨지만 서버는 무시
  - 영향: `ItemPickup`(구급상자/진통제, 수량 1), 수량이 있는 in-scene `WeaponPickup`. 떨군 무기(동적 스폰, `Despawn(true)`)는 정상. 중간 참가자도 같은 문제일 가능성
  - 수정 방향: in-scene 줍기는 디스폰하지 말고 스폰 상태로 둔 채 `_remaining` NV(0 = 숨김)로 모든 피어가 렌더러/트리거를 끄게 하거나, 디스폰 전에 숨김 RPC 를 보낸다. 확인: 호스트가 줍고 클라이언트 `DevTools.Interactables` 에서 사라지는지, 중간 참가자에게도 안 보이는지
- **[이동] 비탈/경사로를 내려갈 때 공중 판정** (2026-10-02 보고)
  - 추정 원인: `SurvivorMotor` 는 접지 중 수직 속도를 -2 m/s 로만 붙인다(`if (IsGrounded && _verticalSpeed < 0f) _verticalSpeed = -2f`). 내려가는 경사에서 필요한 하강 속도(수평 속도 × tan 경사각, 예: 달리기 5.2 m/s·30° ≈ 3 m/s, 스프린트 ≈ 4.4 m/s)가 이보다 크면 캡슐이 바닥에서 떨어져 `CharacterController.isGrounded` 가 꺼진다 → `IsGrounded = false`
  - 영향 (`IsGrounded` 를 쓰는 곳 전부): 공중 가속 4 m/s² 로 조작이 둔해짐, 스프린트 해제, 점프 불가, 무기 `Airborne` → 탄퍼짐 ×2·드래그 ×1.4·보빙 정지, 다리 공중 자세(`SurvivorVisual`), 발소리 끊김·착지음(`SurvivorAudio`). 복제되는 `MotorNet.grounded` 를 통해 다른 피어 화면에서도 공중 자세로 보임. 캠페인 계단/비계 경사로(챕터 2·3), 테스트 야드 경사로에서 재현될 것
  - 수정 방향: 직전 프레임에 접지했고 점프/넉백 상승 중이 아니면 아래로 짧게(스텝 높이 + 여유, 약 0.5m) SphereCast 해서 바닥에 붙이는 ground snap, 또는 하강 속도를 수평 속도 × tan(slopeLimit) 만큼 주기. 판정용으로 짧은 접지 유예(코요테 타임 ~0.1초)를 두면 계단 끝 깜빡임도 줄어든다. 확인: 경사로를 달려/스프린트로 내려가며 `DevTools.Report` 의 `grounded` 가 계속 True 인지, 탄퍼짐(spread)이 2배로 튀지 않는지

**알려진 한계:** (네트워크) 클라이언트 사격 판정 신뢰(치트 방지 없음) · 직접 IP 접속만(외부는 UDP 포트 포워딩) · 호스트가 나가면 세션 종료 · 클라이언트에서 피격 RPC 가 체력 NV 보다 먼저 오면 다운되는 순간 신음이 한 번 더 날 수 있음 · DevTools 상태 명령은 호스트 전용 · (기존) 봇이 가장 가까운 무기(대개 SMG)를 골라 무기 구성이 겹침 · 봇 전투력이 강한 편 · 보빙 주기/발소리 주기가 다리 애니메이션과 독립적 · 좀비는 벽 타기/낙하 링크 없음 · 그림자 포인트 라이트가 많아 섀도 아틀라스 경고 로그 · **플레이어가 죽으면 봇은 목표(세이프룸/버튼/스위치/탑승)를 스스로 진행하지 못하고 버틴다**(전멸하거나 재시작) · 질주 이벤트는 가만히 있으면 순식간에 압도됨(달려야 함) · 합성 목소리는 모음 위주라 말(대사)은 없음 · AudioMixer 없이 코드로 믹스(버스별 볼륨은 `MusicDirector`/`SoundDef.volume`) · 표면 재질별 발소리/착탄 구분 없음(콘크리트 하나)
