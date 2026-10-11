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

- 씬: `L4D_Menu.unity` (메인 메뉴, 빌드 순서 0) / `L4D_Chapter1~5.unity` (캠페인, 1~5) / `L4D_Main.unity` (테스트 야드: 사격장·표적·무기 테이블) / `L4D_OpenField.unity` (오픈 미션, 빌드 순서 7) / `L4D_BattleRoyale.unity` (PVP 배틀로얄, 빌드 순서 8 — 아래 6장 "PVP 배틀로얄") / `L4D_Arena.unity` (PVP 데스매치 맵 "화물 야적장", 빌드 순서 9 — 6장 "PVP 데스매치") / `L4D_Lobby.unity` (PVP 로비, 빌드 순서 10 — 6장 "PVP 로비") / `L4D_ArenaDowntown.unity` · `L4D_ArenaFactory.unity` (데스매치 맵 2·3 "폐허 도심 교차로"·"폐공장", 빌드 순서 11·12) / `L4D_AnimEditor.unity` (애니메이션 편집기 씬, 빌드 목록 밖 — 아래 "애니메이션 편집기")
- **멀티플레이**: 메뉴에서 닉네임 → `호스트 시작`(챕터 1~5 / 오픈 미션 / PVP 배틀로얄 / 팀·개인 데스매치 선택, `GameScenes`) · `PVP 로비`(최대 8명, 방식·팀·봇 참가를 고르고 모두 준비하면 함께 시작, 끝나면 로비로) 또는 `참가`(IP:포트, 기본 7777/UDP — 호스트가 로비에 있으면 로비로 들어간다). 최대 4명(PVP 로비 세션은 8명 — `NetSession.Capacity`), 빈 슬롯은 봇, 중간 참가 시 봇 슬롯 인계, 나가면 봇으로 복귀. 게임 중 **F10 = 나가기**(호스트가 나가면 모두 메뉴로)
- **에디터에서 챕터를 바로 Play** 하면 `NetBootstrap` 이 자동으로 호스트를 시작한다 (혼자 테스트 = 호스트 + 봇 3). 에디터를 클라이언트로 쓰려면 메뉴 씬에서 Play 후 참가
- 빌드 명령줄: `-l4dhost [-l4dchapter n]`(1~5 챕터, 6 오픈 미션, 7 PVP 배틀로얄, 8 팀 데스매치, 9 개인 데스매치 — 8/9 = 화물 야적장, 10/11 = 팀 데스매치 폐허 도심 교차로/폐공장) | `-l4dlobby`(호스트로 PVP 로비) | `-l4dclient <ip>` | `-l4dport <n>` | `-l4dname <닉네임>` (메뉴를 건너뛰고 바로 시작)
- 메뉴 `L4DLike/`
  - `Build Campaign (All Chapters)` · `Build Chapter/1~5` · `Build Test Yard` · `Build Menu Scene` — 씬을 **통째로 재생성** (수동 편집 내용은 사라짐). 챕터 빌드는 흐름 경로 전 구간의 NavMesh 연결을 검증해 `[L4D] Chapter N route: OK/FAIL` 로그를, 저장 후 in-scene NetworkObject 해시를 검사해 `[L4D] <씬>: in-scene NetworkObject N개 해시 OK` 를 남긴다 (Build Campaign 은 메뉴 씬까지)
  - `Build Player (Windows Dev)` — `Builds/Windows/L4DLike.exe` 개발 빌드 (DevTools·PlayerBridge 포함, 첫 빌드 ~4분, 이후 ~15초). 멀티 테스트의 두 번째 클라이언트
  - `Setup Project` — 레이어/충돌 매트릭스/`runInBackground`/오디오 실제 보이스 64/**GPU 인스턴싱 렌더링 설정**(아래 6장 "렌더링")
  - `Reset Weapon Stats` — 무기 에셋을 코드 프리셋으로 덮어씀
  - `Build Open Mission (외곽 농촌 지대)` — 오픈 미션 씬 재생성 (~10초: 지형·거점·NavMesh·검증 `[L4D] OpenField route: OK`·해시)
  - `Build Battle Royale (PVP)` — PVP 배틀로얄 씬 재생성 (490m 지형 + 오픈 미션 거점 + 바깥 고리 거점 8곳 + 전리품·시작 지점·자기장·미니맵, 로그 `[L4D] BattleRoyale route: OK`·`전리품 N개 …`·`minimap: …`·해시). 바뀌면 플레이어 빌드도 다시
  - `Build Arena (데스매치 맵: 화물 야적장)` · `Build Arena 2 (… 폐허 도심 교차로)` · `Build Arena 3 (… 폐공장)` · `Build All Deathmatch Maps` — 데스매치 씬 재생성 (각 ~10초, 로그 `[L4D] Arena|Downtown|Factory route: OK`·해시. 미니맵이 바뀌면 로비 씬도 다시 — 맵 미리보기) · `Build Lobby Scene (PVP 로비)` — 로비 씬(카메라 + `PvpLobby` + `PvpLobbyUI`, 방식별 미리보기 = 각 맵 미니맵)
  - `Build Common Infected` — 커먼 좀비 프리팹 + 애니메이션 클립(`Generated/Animations/Infected/Z_*.anim`)만 다시 생성. 씬에 배치되지 않고 디렉터가 스폰하므로 씬 재빌드 불필요, 플레이어 빌드는 다시(네트워크 프리팹)
  - `Build Survivor Animations` — 생존자 클립 데이터: 외부 이동 클립 팩(기본 = Kevin Iglesias 8방향, + Quaternius UAL·KayKit·CMU 비교 후보) 임포트 설정·측정 → `SurvivorAnimSet`, 무기별 팔 클립(없으면 생성) → `WeaponData.arms` 에 손 자세 굽기. **팔 클립을 Animation 창에서 고쳤으면 이 메뉴를 다시** (굽기 반영). `Reset Weapon Arm Clips` = 팔 클립을 코드 기본값으로 다시 생성(손으로 고친 것 사라짐). 바뀌면 플레이어 빌드도 다시
  - `Animation Editor/Open Editor Scene (애니메이션 편집기)` · `Rebuild Editor Scene` — 애니메이션 편집 씬 열기(없으면 만듦). 아래 6장 "애니메이션 편집기"
  - `Build Humans (인간형 적)` — 인간형 적 프리팹 4개(적대/중립 × 남/여) + 네트워크 프리팹 목록. 씬 빌드도 매번 만든다(씬엔 배치 안 됨, `HumanCamp` 가 스폰). 바뀌면 플레이어 빌드도 다시
  - `Build Gear (인벤토리 장비)` · `Reset Gear Stats` — 장비 9종 데이터(`Generated/Data/Gear`) + DB. 씬 빌드도 매번 부른다(없을 때만 값, Reset = 코드 값으로 덮어씀)
  - `Build Reload Props (장전 소품)` · `Reset Reload Props` — 재장전 때 손에 드는 탄창·산탄 프리팹 + 무기별 기본 설정(비었을 때만) + GSR 장전 손잡이 부품·탄 표시. 무기 빌드(씬 빌드)도 매번 부른다
  - `Build Sounds` — 모든 효과음/음악을 다시 합성 (~13초). 씬 빌드는 없는 WAV 만 합성하므로 **레시피를 고쳤으면 이 메뉴**

| 입력 | 동작 |
|---|---|
| WASD / Shift / Ctrl / Space | 이동 / 스프린트(전방향) / 앉기 / 점프 |
| Space (장애물 앞) · 홀드 · Shift+Ctrl | 파쿠르: 낮은 장애물 뛰어넘기·높은 턱 올라서기 / 누르고 달리면 자동으로 넘고 공중에서는 턱을 붙잡음 / 스프린트 중 앉기 = 슬라이딩(Space 로 점프 연결) |
| Space 빠르게 두 번 | 뛰어들기(Helldivers 2 식): 이동 방향(없으면 정면)으로 몸을 날려 배로 착지 → 엎드림(조준·사격 가능, 이동 키로는 움직이지 않음 — 낮은 틈 밑에서만 기어감) → **Space(점프)로만 일어남** |
| LMB / RMB / R | 사격 / 숄더 조준(어깨 너머 밀착, 조준경 무기 = 1인칭 조준경) / 재장전 |
| F (또는 휠클릭) | 밀치기 — 좀비 경직, 헌터를 밀쳐 구출, 스모커에 끌려가는 팀원을 밀쳐 구출 |
| E | 줍기·문·버튼 / 홀드: 소생(5초) — **홀드 중 이동하면 팀원을 끌고 간다**(배틀필드식, 웅크린 채 느리게) |
| 1 / 2 / 4 / 5 · Q · 휠 | 주무기 / 권총 / 구급상자 / 진통제 · 직전 무기 · 순환 |
| 아이템 들고 LMB / RMB 홀드 | 자신에게 사용 / 앞의 팀원에게 사용(진통제는 전달) |
| T | 손전등 켜기/끄기 (봇은 리더를 따라 켬) |
| Esc / F10 | ESC 메뉴(계속하기·설정·메인 메뉴로·종료) / 세션 나가기 |

## 4. 폴더 구조

```
Assets/_L4D/
  Scripts/
    Net/         Net(권한/시각 헬퍼), NetBehaviour(베이스), NetSession(접속·슬롯), NetBootstrap(NetworkManager 보장·자동 호스트),
                 NetEvents+NetFx(서버→모두 토스트/소리/이펙트/스팅어), NetTypes(RPC/NV 구조체)
    Core/        GameInput(코드 생성 입력+가상입력), Layers, PhysicsUtil, Survivor(레지스트리+네트워크 신원), SurvivorRoster(슬롯별 이름·색·목소리 — 협동 4명, PVP 로비 8명),
                 TeamSpawn(시작 위치), Noise, GameDatabase(Resources), GameFlow(팀 스폰/전멸/승리/씬 전환), GameStats, Campaign(서버 전용 이월),
                 GameScenes(게임 번호 → 씬: 1~5 챕터, 6 오픈 미션, 7 PVP 배틀로얄, 8/9 팀/개인 데스매치(화물 야적장), 10/11 팀 데스매치(도심/공장)), GameRules(모드 규칙 스위치: PVP·팀전·팀 배정·휴전·PVP 피해 배율),
                 GameSettings(볼륨·감도 PlayerPrefs),
                 DevTools(테스트용, #if UNITY_EDITOR||DEBUG) + DevTrace(프레임 기록·예약 입력), PlayerBridge(개발 빌드 원격 제어)
    Player/      SurvivorMotor(관성 이동), ThirdPersonCamera(+ OcclusionFader: 가리는 캐릭터 반투명, ScopeView: 조준경 1인칭 시점), PlayerController, SurvivorVisual(프리미티브 절차 애니), SurvivorModel(휴머노이드 모델 + 클립/절차 애니/IK),
                 SurvivorAnimator(클립 재생 PlayableGraph), SurvivorAnimSet(이동 클립 세트 SO), HumanoidIK(2본 IK·손 방향, 빌더와 공용)
    Weapons/     WeaponData(SO)+WeaponInstance, WeaponArmPose(무기별 팔 클립 + 구운 손 자세 + 장전 소품·손잡이 시점), WeaponHandler(드래그/사격/재장전/교체/밀치기), WeaponModel, GunAnimator(총 자체 애니), ArmRig,
                 ReloadPropDriver(장전 소품 표시, 일반 클래스), GunReloadRig(장전 손잡이·커버·볼트), MagazineRounds(탄창 안 탄 블렌드 셰이프)
    Combat/      DamageInfo(+IDamageable/IShoveable/Team), Health, Hitbox, SurvivorHealth, ReviveTarget, TargetDummy
    Interaction/ Interactable, Interactor, WeaponPickup, AmmoPile, InteractHighlight(포커스/근처 줍는 물건 외곽선, 로컬)
    Items/       SurvivorItems(구급상자/진통제), ItemPickup, GearData(장비 SO: 방탄복·가방·벨트), SurvivorInventory(장비 슬롯·방어막, 서버 권한), GearPickup(장비 줍기·맞바꾸기)
    Infected/    CommonInfected, InfectedVisual, SpecialInfected(베이스), Hunter, Boomer, Smoker, Tank, TankRock, SpecialVisual
    Humans/      HumanNPC(인간형 적: 서버 AI + 복제), HumanNpcModel(표현: Kevin 마네킹 + 클립·조준·손 IK), HumanCamp(무리 스포너)
    Tools/       AnimEditRig(애니메이션 편집기: 클립 데이터·자세·키·저장/불러오기·되돌리기 + 게임 화면 UI)
    Director/    AIDirector, SpawnFinder(스폰 구역 안의 숨은 지점), SpawnZone(감염자 스폰 구역 + 기즈모), Patrol(정찰대: 경로를 도는 좀비/인간형 무리), FlowPath, CarAlarm, PanicTrigger, ZombieNest(오픈 미션 거점 무리)
    Level/       SaferoomDoor, SurvivorZone(베이스) → SaferoomExit / EndSaferoom / TankEventZone / HintZone / GauntletTrigger / RescueZone,
                 CrescendoGate, AlarmSwitch, FinaleController, FinaleRadio, ChapterInfo   (+ Core/Campaign: 챕터 간 이월 상태),
                 OpenMission(오픈 미션 진행), MissionObjective(목표: 홀드/방어)
    Pvp/         BattleRoyale(PVP 배틀로얄: 라운드·자기장·점수·처치 피드·벽, 서버 권한), BattleRoyaleHUD(미니맵·자기장 타이머·처치 피드·결과 문구),
                 Deathmatch(팀/개인 데스매치: 점수·부활·시간, 서버 권한) + DeathmatchHUD(점수 막대·점수판·미니맵·아군 표시), PvpFeed(처치 피드 공용 + KillFeedView),
                 PvpMatch(로비 → 경기 → 로비로 넘기는 정적 값), PvpLobby(로비 상태·준비·팀·시작, 서버 권한) + PvpLobbyUI(로비 화면)
    UI/          HUD(크로스헤어·총구 레티클·탄약·프롬프트·토스트), SurvivorHUD(팀 패널·피격·다운·보스바·결과·접속 상태), MainMenu,
                 PauseMenu(ESC 메뉴), SettingsPanel(소리·조작·키 설정, 메인 메뉴와 공용), UIKit(코드 uGUI 부품), MissionHUD(오픈 미션 목표 목록·마커)
    FX/          FX(파티클 풀·트레이서), Casings(탄피 배출 API·종류) + CasingSystem(종류별 탄피 메시 파티클·튕김 소리), ScreenEffects(URP Volume), LightFlicker, Spinner(헬기 로터 등 회전 장식)
    Audio/       Sfx(효과음 보이스 풀), SoundDef, SoundBank(+SurvivorVoice), SoundIds(네트워크용 사운드 번호), MusicDirector(적응형 음악),
                 SurvivorAudio, AmbientSound, AudioListenerRig
  Editor/        L4DSceneBuilder(공용+테스트야드), Campaign/CampaignBuilder(+ .Chapter1~5), MenuSceneBuilder(메뉴 씬+플레이어 빌드),
                 NetBuildUtil(네트워크 프리팹·NetworkManager·씬 해시), LevelSnapshot(위에서 본 맵 PNG), SpawnZoneBuilder(스폰 구역 배치·검증) + SpawnZoneSceneOverlay(Gizmos 꺼져도 구역·정찰대 표시), Campaign/CampaignBuilder.Patrols(오픈 미션 정찰대 표·검증), Campaign/CampaignBuilder.BattleRoyale(PVP 씬: 미션 걷어내기·전리품·시작 지점·자기장 벽 머티리얼·미니맵 굽기) + .BattleRoyaleOuter(바깥 고리 거점 8곳·도로·숲), Campaign/CampaignBuilder.Arena(데스매치 맵 "화물 야적장" + 데스매치 씬 공용 빌드 `BuildDeathmatchScene`) + .DeathmatchMaps(맵 2·3 "폐허 도심 교차로"·"폐공장", 문·창 벽 `HoleWall`), CharacterModelFactory.Vector(벡터 SMG 모델),
                 SurvivorFactory(생존자 네트워크 프리팹), WeaponFactory, InfectedFactory(+ InfectedAnimations 좀비 클립 생성, InfectedPosePreview 포즈 시트), SpecialFactory(+탱크 바위), HumanFactory(인간형 적 프리팹), AnimEditRigEditor(편집기 Scene 뷰 본 핸들·인스펙터) + AnimEditorSetup(편집 씬·저장 훅), SurvivorAnimationBuilder(생존자 클립 임포트·측정, 무기 팔 클립 생성·굽기), L4DBuildUtil, ClaudeBridge(에디터 원격 제어),
                 CharacterModelFactory(외부 아바타/총 → 생존자 모델·총 프리팹), HumanoidProbe(머슬/본/총/블렌드 셰이프/부품 위치 진단),
                 GearFactory(장비 데이터·배치), CasingFactory(탄피 메시·머티리얼·총별 배출구), ReloadPropFactory(장전 소품·GSR 손잡이 부품·탄 표시), GunAlignment(총 정렬)
                 외부 모델 정리: MaterialToURP(Poiyomi/lilToon/빌트인 → URP), MaterialAudit(셰이더·빈 슬롯 진단), MissingScriptCleaner, AssetFixups, ModelSnapshot(모델 촬영)
    Audio/       Synth(DSP), SfxRecipes, MusicRecipes, AudioFactory(WAV 저장 + SoundBank/WeaponData.sounds 채움)
  Generated/     빌더 산출물 (Materials, Prefabs/{Weapons,Infected,Net}, Data/{Weapons,SoundBank}, Animations/Infected, Terrain(오픈 필드 지형 데이터·레이어·텍스처), NavMesh, Textures, Audio, L4D_PostProfile)
  Resources/L4DDatabase.asset   런타임 공용 레퍼런스 (무기·좀비 프리팹·FX 머티리얼·폰트·NetworkManager/생존자/바위/떨군 무기 프리팹·네트워크 프리팹 목록)
  Fonts/         Freesentation
  Shaders/       CharacterOcclusionFade.shadergraph (`L4D/CharacterOcclusionFade`), InteractHighlightOutline/Rim.shadergraph (`L4D/InteractHighlightOutline`·`Rim`) — 셰이더 그래프, 손으로 편집하는 에셋 (처음엔 스크래치 파이썬이 JSON 생성)
  Animations/    Survivor/Actions/ 동작 머슬 클립 16개 — 뛰어들기·엎드림 8방향·일어서기·파쿠르 3·다운·사망·헌터 제압 (절차 자세를 구워 만든 뒤 손으로 편집하는 에셋, 처음엔 Dive/ 였다) · Survivor/{KevinIglesias(기본, 걷기·달리기 8방향 + 대기·스프린트·낙하, HumanM/F_Model 아바타 — 원본 .meta 유지), Quaternius/UAL1_Standard.fbx(앉기·비교), KayKit, CMU}/ 외부 휴머노이드 클립 원본(임포트 설정은 빌더가, 라이선스 파일 동봉) / Weapons/Arms_<무기>_Hold|Reload|ReloadTac.anim 무기별 팔·손가락 클립 (처음엔 빌더가 생성, 이후 손으로 편집하는 에셋)
ThirdParty/Quaternius/   UAL 1·2 무료판 원본 zip + README (CC0, 2026-10-06 OpenGameArt). UAL2(슬라이딩·오르기·좀비 이동 등)는 아직 임포트 안 함
ThirdParty/KayKit/ · CMU_RancidMilk/ · KevinIglesias/   비교용 이동 클립 팩 원본 + README (2026-10-07 itch.io). 게임에서 쓰는 FBX 만 Assets/_L4D/Animations/Survivor/<팩>/ 에 (CMU 는 TimeMode 고친 사본)
Assets/ENO3D, ENH_DLC, ENH_universal_textmats   외부 VRChat 아바타/장비 에셋 (원래 Poiyomi). 아직 게임에 미사용
Assets/Mono9low (Rastachka 메카 아바타·TKB-19 소총·MP45 칼·탄피/이펙트), Assets/ZZZ_GeneratedAssets (그 최적화 산출물, Rastachka_bake 가 씀)   외부 VRChat 에셋 (원래 lilToon). 미사용
Assets/NanaHASHI_3D/Art/3D/Prop/Vector45   외부 총 에셋 (KRISS Vector .45 — FBX·텍스처·프리팹). 새 주무기 "벡터" 모델 (`CharacterModelFactory.Vector.cs` → `Generated/Prefabs/Characters/KrissVector_SMG.prefab`). ⚠ 2026-10-11 현재 git 에 안 올라가 있다(사용자가 직접 커밋)
Assets/Tier6 Performance/2023/GRAVE 18 REV   외부 VRChat 총 에셋 (글록 18 계열, 원래 lilToon → URP 변환). 권총 모델로 사용 (`CharacterModelFactory.Pistol.cs` → `Generated/Prefabs/Characters/GRAVE_Pistol.prefab`)
   → 모두 URP 머티리얼로 변환됨(구운 텍스처는 각 폴더의 URP_Baked/), VRChat SDK·FaceEmo 컴포넌트/에셋과 FinalIK 데모·VRC 개발 도구는 정리됨.
     Rastachka.prefab 에는 FinalIK 컴포넌트(VRIK·FullBodyBipedIK·FABRIK×6·GrounderFBBIK)가 남아 있어 FinalIK 본체(Plugins/RootMotion)는 유지 — 게임 캐릭터로 쓰려면 이 컴포넌트를 끄거나 지울 것
Tools/Claude/    ub.sh, sync.sh, pb.sh, run_player.sh, verify/(gen.ps1, build.sh) — 에이전트용 테스트 도구 (아래 7장)
Builds/          플레이어 빌드 출력 (gitignore)
AssetBackups/    외부 에셋 작업 전 원본 (MaterialToURP_<시각>/ = 변환 전 머티리얼(첫 Poiyomi 변환은 Poiyomi_20261003_131640/), Cleanup_20261003/ = 정리로 뺀 파일들(_moved*.txt 목록), EyeFix/) — 되돌릴 때 같은 경로로 복사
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
- 사격: 소유자가 로컬 히트스캔 → `ShotRpc(SendTo.NotMe)` 에 착탄 결과(점·대상 NetworkObjectId·피해·헤드샷·맞은 부위·트레이서)를 실어 보냄 → 서버가 `TakeDamage`(피해량은 무기 최대×4 로 자름) + 소음, 다른 피어는 섬광/총성/트레이서/착탄 재현. 처치 히트마커는 복제된 체력으로 예측. **클라이언트 판정을 신뢰한다(협동 게임, 치트 방지 없음)**
- 손전등: 켜짐 상태만 소유자 쓰기 NV, 빛/렌즈/빛줄기/소리는 각 피어가 상태 변화로 재현 (중간 참가 시 딸깍 없이 현재 상태로)
- 무기: 총구 각도(`AimNet`)와 무기 상태(`LoadoutNet`: 주/보조·현재 슬롯·탄약·재장전)를 소유자 쓰기 NV 로. 원격은 모델 교체·재장전 3단 소리를 상태 변화로 재현. 지급/탄약 보충은 서버가 판단해 `GiveRpc/SetAmmoRpc/RefillRpc(SendTo.Owner)`. 원격 플레이어의 교체될 무기(드롭)는 서버가 보이는 상태로 계산해 `DroppedWeapon` 프리팹을 스폰
- 밀치기: 소유자가 원뿔 판정 → `ShoveRpc` (서버가 경직/구출/피해)
- 체력: `SurvivorHealth` 는 영구 HP + "임시 HP 값 + 서버 시각" (각 피어가 같은 감소식으로 계산, 매 프레임 전송 없음), 다운 체력도 같은 방식. 플래그/다운 횟수/담즙 끝 시각/제압자/끄는 사람/소생 진행 복제. 피격 이벤트는 `DamagedRpc`, 다운/소생/사망은 플래그 변화로 클라이언트에서도 같은 C# 이벤트를 올림 → 목소리·HUD·음악이 그대로
- 서버가 정하는 이동: 스모커 혀/끌면서 소생의 강제 속도 = `SurvivorMotor.ForcedVelocity`(서버 쓰기 NV → 소유자 적용), 끄는 쪽 웅크림 = `IsDragging` NV, 넉백 = `ImpulseRpc(Owner)`, 순간이동 = `TeleportRpc(Owner)` + `NetworkTransform.Teleport`. 끌려가는 쪽 회전은 그 소유자가 한다. 원격 플레이어를 끌 때는 왕복 지연 때문에 보정 게인 10 → 4
- 상호작용: 소유자가 포커스 계산 + E → `BeginRpc/CancelRpc` → 서버가 즉시 사용/홀드 진행(서버 거리 검사는 콜라이더 기준 포커스와 지연을 감안해 range+1.5m). 홀드 대상·시작 시각 복제 → 진행 바·팔 자세·총 집어넣기(`WeaponHandler.Holstered` 는 아이템/홀드 대상에서 계산되는 읽기 전용 값)
- 아이템: `SurvivorItems` 는 서버 권한 (소지/꺼낸 아이템/사용 대상·시작 시각). 소유자는 꺼내기/집어넣기/LMB·RMB 홀드 변화만 RPC
- 감염자: 서버 AI(클라이언트는 NavMeshAgent 끔) + `NetworkTransform`(서버, 회전 xyz). 커먼은 상태·시작/끝 시각·진입 목소리를 한 NV 로, 사망은 `DeathRpc`(피/머리 날아감/소리), 쓰러지는 몸은 서버 물리 → NT. 체격/셔츠/움직임 버릇은 NetworkObjectId 시드. 잘린 부위 = 서버 쓰기 비트마스크 NV(`_limbNet`) → 각 피어가 폴링해 숨기고 조각/피(중간 참가는 연출 없이), 부위별 피격 반동은 착탄을 재현하는 모든 피어에서(`InfectedVisual.React`). 애니메이션은 각 피어가 복제된 상태로 같은 클립을 재생하고 판정은 각자 보이는 팔다리 기준. 특수는 행동 단계(`NetPhase`)·경직 끝 시각·제압 대상 복제 → `Pose*`, 혀 선·구토·탱크 발소리는 각 피어. 탱크 바위는 네트워크 프리팹
- 레벨: 문 열림/잠김, 셔터 시작 시각(진행도는 서버 시각으로 계산), 버튼/무전기 사용, 줍기 남은 수(0 이면 in-scene 은 디스폰하지 않고 모든 피어가 모양·트리거를 끈다 — `Interactable.ShowDepleted`, 2026-10-10 "클라이언트에서 안 사라짐" 수정), 차량 경보 작동 시각, 질주 상태, 피날레 단계/마감/보트 출발 시각, 오픈 미션 목표 상태·방어 진행도·멈춤(0.2초마다). 영역 판정(`SurvivorZone`)은 서버, `HintZone` 만 각자 자기 생존자 기준
- 1회성 이벤트(토스트·스팅어·호드 함성·피 튀김 등): 서버 코드는 `NetFx.Toast/Sound/SoundAttached/Stinger/BloodBurst…` → 자기 화면 + `NetEvents` RPC. 사운드는 `SoundIds`(SoundDef id 정렬 번호)로 보낸다
- 디렉터 템포/패닉은 NV, 생존자별 긴장도는 `Survivor.Intensity` NV (클라이언트 음악 강도)

**세션 / 씬 흐름**
- `NetworkManager` 는 씬에 두지 않는다: `GameDatabase.networkManager` 프리팹(NetworkManager+UnityTransport+NetSession)을 `NetBootstrap` 이 생성(DontDestroyOnLoad), 네트워크 프리팹은 `NetSession.Awake` 에서 `db.networkPrefabs` 를 런타임 등록 (ForceSamePrefabs)
- 접속 승인: 닉네임 payload, 정원 초과 거부 — 정원 = `NetSession.Capacity`(`StartHost(scene, port, capacity)`: 협동 4 = `Net.MaxPlayers`, PVP 로비 8 = `Net.MaxSlots` — 메뉴 `PVP 로비`·`-l4dlobby`·로비 씬 바로 Play), 슬롯 0 ~ 정원-1. 슬롯 배정은 서버의 `clientId → slot` (호스트 = 0, StartHost 전에 등록). 챕터가 바뀌어도 유지. NGO 는 `OnSynchronizeComplete` 가 접속 콜백보다 먼저 올 수 있어 양쪽에서 배정한다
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
`PlayerController/Bot.Update`(입력 채움) → `ThirdPersonCamera.LateUpdate`(50) → `AudioListenerRig`(60) → `WeaponHandler`(100, 조준·사격) → `ArmRig`(110) → `SurvivorModel`(120, 자세·조준 피벗·장전 소품) → `ScopeView`(130, 조준경 시점) → `HUD`(200) → `SurvivorHUD`(210)

### 렌더링 / GPU 인스턴싱 (2026-10-07, `L4DSceneBuilder.SetupRendering`, `Setup Project` 가 적용)
- **해 그림자 2단계**(2026-10-10, 이전 4단계 — `SetupRendering` 이 URP 에셋 단계 수를 2 이하로, 나누는 지점 25% = 12.5m) + **시야 거리 = 안개로 계산**(`ThirdPersonCamera.fogFarClip`: 씬 안개가 1% 만 남기는 거리, 최소 60m · 최대 씬 값 300m — 카메라 배경이 안개 색이라 화면 차이 없음. 챕터 1 77 · 2 72 · 3 195 · 4 89 · 5 102 · 테스트 야드 134 · 오픈 미션 204m). 오픈 미션 개발 빌드 같은 시점 번갈아 측정: 프레임 12.2/11.9 → 11.1/10.8ms, 메인 스레드 −1.1ms, SetPass 455 → ~360, 삼각형 392만 → ~275만. 에디터 같은 시점 드로우콜 1,323 → 1,011, 테스트 야드 1,843 → 1,488. 204m/300m 화면 비교에서 차이 없음. 비교 `DevTools.Perf cascades,4` / `Perf far,0`(예전 300m) → `Perf reset` · `Perf far,1`
- URP **GPU Resident Drawer = Instanced Drawing**(같은 메시 + 같은 머티리얼을 BatchRendererGroup 로 자동 인스턴싱. Forward+ 필요 — 이미 Forward+) + **GPU 오클루전 컬링** + **작은 메시 컬링(화면 0.5%)** + BatchRendererGroup 셰이더 변형 Keep All(GraphicsSettings `m_BrgStripping`) + **정적 배칭 끔**(합친 메시는 인스턴싱 불가). 레벨·나무·바위·소품이 거의 전부 공유 프리미티브(큐브/구/원기둥)라 대상이 많다
- 측정(`DevTools.RenderStats`, 개발 빌드 1280×720, 오픈 미션 4시점 / 챕터 1 3시점): 정적 배칭 6.32·4.70·4.64·4.55ms → **GRD 만 켜면 8.0·6.6·6.5·7.6ms 로 오히려 느려짐**(정적 배칭 + SRP Batcher 가 이미 CPU 를 덜 쓰고, GRD 는 인스턴스 관리 비용 + SetPass 2배) → GRD + 오클루전 4.72·5.07·4.77·4.64ms (가장 무거운 들판 전경 −25%, 삼각형 289만→129만, 나머지 ±0.4ms). 챕터 1: 5.27·4.61·4.40 → 5.14·4.65·4.21. 에디터에선 드로우콜 −55~60%(4,223→1,698 등)
- 화면 비교로 사라지는 물체 없음 확인, 가림 반투명(MaterialPropertyBlock)·상호작용 하이라이트(`Graphics.RenderMesh`) 정상. 비교: `invoke L4D.EditorTools.L4DSceneBuilder.SetupRenderingNow occ|on|off`(기본 occ, on = GRD 만, off = 정적 배칭) → 플레이 다시 시작/플레이어 빌드 다시
- **성능 진단 (2026-10-10, 사용자 보고 "CPU 70~80%, 안정적인 60프레임이 안 나옴, 드로우콜 2000+")**: 오픈 미션 에디터 플레이 = 프레임 18~31ms(드로우콜 ~2,800, SetPass ~430, 삼각형 ~390만)인데 **개발 빌드(1280×720)는 6.4~9.6ms(100~150fps)** — 차이의 대부분이 에디터: 플레이 중 보이는 Scene 뷰가 장면을 한 번 더 그려 메인 스레드 +6~12ms, Game 뷰 표시 +4ms. Game 뷰 최대화(Scene 뷰 가려짐)만으로 31 → 18ms
  - 드로우콜 내역(오픈 미션, 끄기 실험): 해 그림자 4단계가 절반(끄면 2,721 → 1,357) · 인간형 적 13명 −1,213(스킨드 부품 ~10개 × 본 패스 + 그림자 단계) · 좀비 100마리 −963~1,208 · 생존자 4명 −711(삼각형은 생존자가 −259만 = VRChat 아바타: Rastachka 1명 스킨드 75개, ENO 1명 18~21만 삼각형) · 나무 1,551개 −53(GPU 인스턴싱 정상) · 소품 −383. 테스트 야드는 생존자 4명이 드로우콜 63%·삼각형 85%
  - 좀비가 인스턴싱이 덜 되는 이유: 같은 메시·머티리얼이어도 GPU Resident Drawer 는 그림자 단계 조합·이번 프레임 움직임(HasMotion)·좌우 반전마다 그리기 명령을 나눈다(`InstanceCuller` 의 bin) → 들판에 흩어지고 애니메이션 평가가 띄엄띄엄인 좀비는 잘게 쪼개진다(테스트 야드 1마리당 ~4 → 오픈 미션 ~10). 셔츠 색 MaterialPropertyBlock(1마리당 1개)은 인스턴싱 밖(지우면 −165 드로우콜 · −161 SetPass)
  - 빌드 메인 스레드 내역(PlayerLoop 6~9ms): 스크립트 LateUpdate ~2~3ms(인간형 적 표현 0.49 · 생존자 모델 0.39 · 좀비 애니 0.11 · 좀비 AI 0.07ms + HUD 등), 메인 카메라 렌더 1.6~2.5, 스키닝 1.2~1.5, 애니메이터 0.4~1.1, 렌더러 경계 갱신 0.7, 컨스트레인트 0.5, 물리 0.2~0.5. 끄기 실험(PlayerLoop): 기준 8~9.2 → 생존자 숨김 6.6 · 인간형 적 숨김 6.7 · 감염자 숨김 7.3 · 그림자 단계 2 7.3 · 해 그림자 끔 7.6 · 캐릭터 그림자 끔 7.7ms
  - 측정 도구는 아래 8장 "성능". 스크립트별 프로파일러 마커 `L4D.<클래스>.Update/LateUpdate`(InfectedVisual·SurvivorModel·HumanNpcModel·WeaponHandler·SurvivorVisual·InteractHighlight·SpecialVisual·CommonInfected·HumanNPC·AIDirector) — Unity 프로파일러 창에도 이 이름으로 보인다
- ⚠ BatchRendererGroup 변형 때문에 셰이더가 많아 **첫 플레이어 빌드 ~24분**(이후 증분 15~20초). 에디터는 플레이 시작 직후 몇 초 셰이더 컴파일로 끊긴다(측정은 예열 후)

### 레이어 / 물리 (`Layers.cs`, `L4DBuildUtil.SetupLayers`)
- 8 Survivor · 9 Infected · 10 Debris(시체) · 11 Interactable(트리거) · 2 Ignore Raycast(이벤트 영역). 인간형 적의 판정 콜라이더도 9 Infected (사격·근접·밀치기·바디블록 그대로, 죽으면 Debris)
- **Survivor↔Infected 물리 충돌은 의도적으로 끔.** 좀비 무리가 CharacterController 를 밀거나 발판이 되던 문제 때문. 대신 `SurvivorMotor.ApplyBodyBlock` 이 좀비 쪽으로 향하는 속도를 깎고(바디블록), `CommonInfected.KeepOffSurvivors` 가 0.7m 거리 유지.
- Debris 는 캐릭터와 충돌 안 함. 사격 마스크 = Default|Survivor|Infected.

### 이동 / 카메라
- `SurvivorMotor`: 목표속도로 `MoveTowards` 가감속(지상 16/13 m/s², 공중 4), 달리기 5.2 / 스프린트 7.6 / 앉기 2.2, 스프린트 방향전환 드래그, 넉백 `AddImpulse`, 끌려감 `ForcedVelocity`, 누운 자세 `Prone`(캡슐 0.7m).
  - **바닥 붙이기**(2026-10-05, `groundSnapDistance` 0.5m): 직전 프레임에 서 있었고 올라가는 중(점프/넉백)이 아니면 캡슐 아래 구를 SphereCast 해 걸을 수 있는 경사면 그만큼 내린다. CharacterController 는 내리막에서 떠서 공중 판정(스프린트 해제·탄퍼짐 ×2·공중 자세)이 나던 문제. 오픈 필드 언덕을 스프린트로 내려가도(하강 4 m/s) grounded 유지 검증
  - **step offset 천장 제한**(2026-10-06, `LimitStepOffset`): CharacterController 는 옆으로 가기 전에 stepOffset(0.4) 만큼 올려 보는데, 낮은 틈에서는 올라간 캡슐 머리가 천장 모서리에 걸려 막혔다(슬라이딩/앉아서 지나가기) → 매 프레임 머리 위와 가는 쪽 바로 앞의 빈 공간만큼만 올린다
- **파쿠르**(2026-10-06, `SurvivorMotor` 소유자 시뮬레이션 + `ParkourNet` 복제):
  - 감지(`TryParkour`): 여러 높이 레이(땅 0.3~1.1m 6줄, 공중 0.5~1.3m 6줄 — 낮은 것부터, 처음 맞은 벽) → 벽면(수직, 진행 방향과 60° 이내) → 그 위에서 아래로 윗면 높이(벽에서 4cm·10cm 안쪽 두 번 — 얇은 난간 윗면) → 윗면이 끝나는 깊이. 착지면이 가파르게 나오면 바로 아래로 다시 쏴 법선 확인. 0.45~1.35m 이고 1.9m 안에서 끝나며 너머에 착지할 곳이 있으면 **뛰어넘기**, 아니면 2.25m(공중 2.65m)까지 **올라서기**(천장이 낮으면 웅크린 채). 실패 이유는 `ParkourFail`(Report `pkFail`, 뛰어넘기·올라서기 실패 이유와 높이·깊이를 같이)
  - ⚠ 2026-10-07 수정: 오픈 미션 작은 집 앞 울타리를 못 넘던 원인 = 아래 난간·기둥이 **콜라이더 없는 장식**(Part)이고 감지 레이가 0.35/0.9m 두 줄이라 0.70~0.80m 위 난간을 놓쳤다 → 울타리 아래 난간·기둥에 콜라이더(기둥 0.85m 로 낮춤 — 위 난간 틈이 있어야 뛰어넘기) + 레이 여러 줄 + 윗면 안쪽 두 번
  - 입력: 장애물 앞에서 Space(없으면 그냥 점프), Space 를 누르고 이동하면 닿는 장애물을 알아서 넘고, 공중에서 누르고 있으면 턱을 붙잡는다(0.05초마다 검사). 끝나면 0.25초 쿨다운
  - 이동: 뛰어넘기/올라서기 동안 **CharacterController 를 끄고** 경로를 따라간다 — 뛰어넘기 = 3차 베지어(시작 → 벽 앞 위 → 먼 모서리 위 → 착지, 시간 = 경로 길이 / 들어온 속도×0.9, 0.4~0.77초, 끝나면 들어온 속도 유지), 올라서기 = 벽 앞으로 붙어 턱 높이까지(60%) → 윗면으로(40%), 0.45+0.22×높이 초. 다운/제압/스모커 혀/순간이동이면 그 자리에서 취소
  - 슬라이딩: 스프린트(≥5.6 m/s) 중 앉기를 누르면 속도 ×1.12 → 0.85초 동안 앉기 속도로 감속, 방향은 초당 50°만 틀고 캡슐 0.85m(1.15m 틈 통과, 앉은 키 1.2 는 못 지남). 낮은 틈 밑에서는 앉은 키가 들어갈 때까지 계속 미끄러진다. Space 면 일어서며 그 속도로 점프, 막히거나 떨어지면 끝
  - 동작 중엔 총을 내리고 사격/조준 불가(`PlayerController`), 올라서기 중엔 두 손이 턱을 잡으므로 총을 숨긴다(`WeaponHandler.Holstered`), 몸 방향은 모터가 정한다. 봇은 파쿠르를 쓰지 않는다
  - 복제: 소유자 쓰기 NV 하나(종류·시작 서버 시각·길이·손 짚는 점·방향·윗면 높이), 위치는 기존 NetworkTransform. 다른 피어의 진행도 = (Net.Now − 시작 − 0.1초 보간 지연) / 길이. 동작 중 `MotorNet.grounded=false`
  - 자세(`SurvivorModel.UpdateParkour/ParkourLeg`, 진행도 창 함수 가중치. 2026-10-07 부터 이 자세를 구운 `Parkour_*` 동작 클립으로 재생 — 아래 뛰어들기의 "동작 클립"): 뛰어넘기 = 골반 −0.42m·왼쪽으로 기울어 왼손으로 윗면을 짚고 두 다리를 오른쪽으로 접어 넘김 / 올라서기 = 두 손으로 턱을 잡고 오른발은 벽, 왼 무릎을 턱 위로 / 슬라이딩 = 골반 0.4m 높이·뒤로 32° 젖힘, 오른 다리를 앞으로 뻗고 왼 다리는 접고 왼손으로 바닥을 짚음(목/가슴은 앞으로 보정)
  - 소리(`SurvivorAudio.UpdateParkour`, 각 피어): 뛰어넘기/올라서기 시작 = `vault`(손바닥 퍽 + 휙 + 장비), 올라서기 끝 = 발소리, 슬라이딩 = `slide`(바닥 마찰 루프 같은 1회성, 끊기면 페이드)
  - 테스트 야드 코스(사격장 동쪽, +x 로 달림): z=4 줄 난간 0.9 → 벽 1.25 → 넓은 탁자 1.0×1.6 → 블록 1.9(올라서기) → 턱 2.5(점프 후 공중에서 붙잡기), z=10 줄 1.15m 틈(슬라이딩)
  - 좀비는 수직 2.1m 차이까지 공격한다(턱/차 위에 올라선 생존자, 이전 1.6m)
- **뛰어들기**(2026-10-07, Helldivers 2 식, `ParkourKind.Dive → Prone → GetUp` — 파쿠르와 같은 소유자 시뮬레이션 + `ParkourNet` 복제):
  - 입력(`PlayerController`): Space 첫 번째는 그대로 점프(장애물 앞이면 파쿠르), 0.3초 안에 두 번째면 `Motor.Dive(이동 방향)` — 이동 입력이 없으면 몸이 보는 쪽. 땅이거나 점프한 지 0.6초 안이면 공중에서도(첫 Space 의 점프 곡선에서 이어서), 슬라이딩에서도 된다. 뛰어넘기/올라서기·다운·제압·끌기 중엔 안 됨
  - 이동(`SurvivorMotor.StartDive/Land/UpdateProne`, CharacterController 켠 채): 수평 7.2 m/s(그 방향 속도가 더 빠르면 그대로) + 위로 4.2 m/s, 공중에선 방향 조종 없음, 캡슐 0.9m → 착지하면 엎드림(캡슐 0.7m), 배로 미끄러지며 10 m/s² 로 감속. 달리다 뛰면 약 3.4m 날아 2.5m 미끄러진다. **일어서기 = Space(점프)만**(2026-10-11 사용자 요청 — 이전엔 이동·스프린트·앉기도): 엎드린 지 0.35초 뒤 Space 면 일어서기 0.45초(앉기를 누르고 있거나 머리 위가 낮으면 앉은 채, 앉은 키도 안 되면 계속 엎드림). 엎드린 동안 이동 키로는 움직이지 않는다(낮은 틈 밑만 예외, 아래). HUD 에 "[Jump 키] 일어서기" / 낮은 틈 밑이면 "머리 위가 낮아 일어설 수 없다 · 이동 키로 기어 나가기". 끝나면 0.5초 쿨다운
  - **기어가기 = 낮은 틈 밑에서만**(2026-10-07 버그 수정 "앉아야만 지나가는 틈으로 뛰어들면 못 일어남"으로 시작. 2026-10-11 하루 동안 항상 기어가게 했다가 같은 날 사용자 요청 "의도하지 않은 기능, 끼는 상황이 아니면 움직이지 않게"로 되돌림): 머리 위가 막혀 앉은 키로도 못 일어서면(`SurvivorMotor.UnderLowCeiling` = `!HasHeadroom(crouchHeight)`, 엎드린 동안 매 프레임) 이동 키로 엎드린 채 기어간다(`proneCrawlSpeed` 1 m/s, 착지 미끄러짐이 1.5 m/s 아래로 줄었거나 1.2초 지난 뒤, 앞쪽 입력일 때만 초당 140° 몸 방향 전환, `IsCrawling`). 머리 위가 트이면 멈추고 Space 로 일어선다(예전처럼 저절로 일어서지 않음 — 일어서기는 Space 만). 평지에선 이동 키를 눌러도 0 m/s. 확인: 테스트 야드 평지 다이브 → 이동 키 2초 = 위치 그대로 / 1.15m 바(x 26.4~27.6, z 10) 밑으로 다이브 → Space 무시 → 이동 키 1 m/s 로 27.88 까지 기어 나와 멈춤 → Space 로 일어섬, 안내 문구 촬영
  - 엎드림 중 조준·사격 가능(`WeaponHandler.Crouching` 취급 = 탄퍼짐 ×0.75). **다리(몸 방향)는 엎드린 방향에 고정**(돌아눕지 않음)이고, 화면을 돌리면 상체가 몸 긴 축으로 굴러 따라간다(사용자 요청, 배틀필드식 — `SurvivorModel.UpdateProneRoll/ProneUpperBody/LookHead`): 총구가 다리 방향에서 35° 까지는 배를 깐 채 허리·가슴을 월드 위축으로 비틀기 → 100° 에 모로 누워(구르기 90°, 가슴이 조준 쪽) → 170° 에 등을 대고(180°) 벌린 다리 사이로 겨눈다(상체 일으킴 `supineCrunch` 20°, 처음엔 55° 였는데 머리가 바닥으로 젖혀졌다). **등을 대면 총을 들어 올린다**(2026-10-07 사용자 요청 "가슴은 밑으로, 팔은 조금 위로"): 조준 피벗을 오른쪽 어깨에서 가슴 가운데 쪽으로 60%(`supineGunCenter`) + 위로 0.22m(`supineGunLift`) — 손은 총을 따라 배 위로 올라온다. 상태 가중치(`_supineS`, 평활한 조준 각에서 같은 구르기 곡선 × `_proneS`)라 동작 클립 재생 중에도 적용, 135° 에선 일부만. 실행 중 조정 `DevTools.Supine crunch,lift,center`. 골반은 구르기의 60% 만 따라가다 등을 대면 다 따라가(±180 을 넘어도 같은 자세라 안 튐), 무릎·발끝은 구른 몸 앞쪽으로, 머리는 바인드 자세의 얼굴 방향을 총구 쪽으로 돌린다. 구르기는 초당 9 로 평활
  - **공중 8방향** (2026-10-08, 사용자 피드백 "정면을 보고 뒤로 다이브하면 어색"): 몸은 뛰어든 방향으로 돌아 날아가는데 예전엔 조준 방향과 무관하게 늘 배를 깐 슈퍼맨이라, 뒤로 뛰면 카메라 쪽으로 엎어져 날아가다 착지 후 등으로 굴렀다 → 엎드림과 같은 구르기 곡선을 공중에도: 총구가 뛰어든 방향에서 돌아간 각도(몸 기준) 0° = 배(앞으로 뛰어듦) / 90° = 모로(옆으로, 가슴이 조준 쪽) / 180° = **등을 대고**(뒤로 뛰어듦, 발 너머로 겨눔). 공중은 다리가 땅에 없으니 골반까지 통째로, 기울어진 몸 긴 축(머리 방향)으로 구른다(`_airShare` — 머리 높이가 구르기와 무관). 착지하면 같은 각도의 엎드림 자세로 이어진다. 클립 `Dive_Air_000~315`(엎드림처럼 이웃한 두 장을 조준 각도로 섞음, `SurvivorActionClips.airDirs`, 없으면 예전 한 장 `Dive_Air`). 엎드림 공식은 그대로(공중 몫이 0 이면 같은 식)
  - 자세(`SurvivorModel`, 진행도 가중치 `_dive/_proneW/_kneel`): 공중 = 골반을 72° 앞으로 눕혀 다리를 뒤로 늘어뜨림(슈퍼맨), 엎드림 = 88° 눕혀 골반을 바닥 0.2m·0.2m 뒤로, 다리는 뒤로 뻗고 발끝이 바닥, 고개를 들고 조준 좌우는 월드 위축으로 가슴·머리. 일어서기 = 팔로 밀며 눕힘이 풀리고 오른발을 앞에 딛고 왼 무릎을 꿇었다가 선다. 총·손은 기존 무기 팔 IK 그대로(조준 피벗이 어깨를 따라 바닥 높이로)
  - 소리(`SurvivorAudio`): 뛰어들 때 `vault`(휙+장비), 배로 착지 = `land` + `slide`(쓸림), 일어설 때 발소리
  - **동작 클립**(2026-10-07, `Animations/Survivor/Actions/*.anim`, `GameDatabase.actionClips` = `SurvivorActionClips`): 뛰어들기·파쿠르·다운 계열의 절차 자세를 휴머노이드 머슬 클립으로 구워 두고 그 클립을 재생한다. **이후엔 Animation 창에서 손으로 다듬는 에셋**(다시 구우면 덮어씀)
    - 클립 24개, 세 묶음(묶음마다 다 있어야 켜짐 — `HasDive/HasParkour/HasDown`): 뛰어들기 = `Dive_Air_000~315`(공중 8방향, 2026-10-08) + `Dive_Air`(예전 한 장, 8방향이 없을 때) / `Prone_Aim_000~315`(엎드림 조준 8방향: 다리 반대쪽 0° 부터 시계 방향 45°씩, 배·모로·등) / `Prone_GetUp`(0.45초 16키) · 파쿠르 = `Parkour_Vault`(뛰어넘기 길이 16키) / `Parkour_Mantle`(올라서기 1.5m 기준 길이 16키) / `Parkour_Slide`(한 자세) · 다운 = `Down_Idle`(주저앉아 뒤로) / `Dead`(옆으로) / `Pinned_Hunter`(등을 대고 얼굴 막기) — 한 자세 클립은 같은 키 2개
    - 재생(`SurvivorAnimator`): 이동 믹서에 같이 넣고 동작 가중치 합만큼 이동 가중치를 줄인다(합이 1 을 넘으면 정규화). 엎드림은 평활한 조준 각도의 이웃한 두 클립을 섞고, 일어서기·뛰어넘기·올라서기는 진행도로 시각. `SurvivorModel` 은 상태 가중치(`_diveS/_proneS/_getUpS`, `_vaultS/_mantleS/_slideS`, `_downS/_deadS/_pinnedS`)를 계산해 그 묶음 클립이 있으면 클립으로, 없으면 절차 자세 가중치(`_dive`, `_vault`, `_down` …)로 보낸다(클립을 지우면 절차로 돌아간다). 조준 여부·총 자세·손 IK 같은 판단은 항상 상태 가중치로 → **세상에 따라 달라지는 손은 클립 위에 그대로**: 올라서기 = 턱 잡는 두 손, 뛰어넘기 = 윗면 짚는 왼손, 슬라이딩 = 바닥 짚는 왼손, 사망/제압 = 팔 자세. 동작 클립 중(`_actionW`)엔 발 고정·다리 비틀기·선 자세 조준 비틀기·관성 기울기·**발 지면 보정**을 끈다(다운 땐 몸이 바닥보다 5cm 떠 있어 보정이 몸 전체를 내려 허벅지가 바닥에 묻혔다)
    - ⚠ **`Prone_Aim_180.anim` 은 사용자가 Animation 창에서 직접 다듬은 클립**(2026-10-07: 척추·가슴 굽힘을 줄이고 고개·다리·팔·RootQ 조정, 두 키 같은 값) → 다시 구울 땐 `WriteActionClips 이름;이름` 으로 **필요한 클립만** 쓸 것(인자 없이 부르면 16개 전부 덮어씀). 팔은 클립이 아니라 무기 팔 IK(총을 쥠)가 정하므로 팔 위치는 조준 피벗(`supine*`)으로 조정한다
    - 확인: 엎드림 0°·60°(45/90 블렌드)·90°·135°·180°·−90° 촬영 + 0/90/180° 뼈 위치 1cm 안, 뛰어넘기 0.37/0.60·올라서기 0.31/0.55/0.81·슬라이딩 진행도 촬영, 다운·헌터 제압·사망 촬영 + 다운 뼈 위치(머리·골반·무릎·발) 절차와 0.00 차이
    - 굽기: 플레이 중(테스트 야드, 봇·디렉터 끔) `invoke L4D.DevTools.BakeActionClips [이름 앞부분]`(예: `Dive_Air_` = 공중 8방향만 굽기) → `BakeActionStatus` 가 `done N clips` → `invoke L4D.EditorTools.SurvivorAnimationBuilder.WriteActionClips [이름;이름]`(저장 + DB, 플레이 중이면 그래프 다시 만듦. 이름을 주면 그 클립만). 내 생존자를 그 자리에 엎드린 상태(`DevForceProne`)로 두고 `SurvivorModel.Bake`(자세 가중치·조준 각·진행도 고정, 평활 없음, 파쿠르 손 짚는 점은 몸 기준 그럴듯한 자리)로 절차 자세를 세운 뒤 `DevTrace.LateUpdate`(실행 순서 500, SurvivorModel 뒤)에서 `CaptureHumanPose`. 대기는 프레임 수로 — `WaitForEndOfFrame` 은 Game 창이 그려지지 않으면(다른 Unity 탭을 보는 중) 오지 않아 굽기가 멈췄다. `Build Survivor Animations` 는 폴더에 있는 클립을 DB 에 넣기만 한다
    - ⚠ 이때 찾은 버그: **무기 팔 클립(`_hold/_reload`)의 발 IK 가 켜져 있었다** — 팔만 마스크해도 팔 클립(서 있는 다리 자세)의 발 목표가 발을 끌어당겨, 엎드림 클립에서 다리가 몸 쪽으로 접혔다(Playable 평가 직후 허벅지 머슬 1.01 vs 클립 0.07). `SetApplyFootIK(false)` 로 고친 뒤 앉아 걷기 디딘 발이 완전히 고정(미끄러짐 0)되고, 걷기는 0.27→0.4 m/s 안팎, 달리기·옆걸음은 그대로(0.2~0.4, 측정 잡음 있음)
  - 복제: 원격 피어는 단계·진행도로 같은 자세, 공중 단계는 `MotorNet.grounded=false`, 엎드림/일어서기는 땅. 에디터 호스트 + 빌드 클라이언트로 원격 뛰어들기·엎드림·일어서기 확인
  - 확인: `Report`/`TeamInfo` 의 `pk=Dive|Prone|GetUp:진행도 ccH`. 재현: `Move 0,1` → `Trace 3,frames` + `Press Jump` + `After 0.15,Press,Jump` (+ `After 0.3,Move,0;0` 로 엎드린 채 멈춤)
- 몸 회전: 평소 이동 방향, 조준 중이거나 사격 후 1.2초는 카메라 방향 (HD2Like 규칙).
  - **총-몸 각도 제한**(2026-09-30): 총(팔)은 항상 크로스헤어를 따라가므로, 몸 방향이 총구 수평 방향에서 `maxAimTwistRight` 60°(총이 몸 오른쪽) / `maxAimTwistLeft` 45°(총이 가슴 앞, 오른쪽 어깨 피벗이라 좁음)를 넘으면 몸이 따라 돈다. 정지 중엔 필요한 만큼만 돌고, 이동 방향이 한계를 넘으면 뒤쪽일수록 조준 방향으로 모아 정후진 = 조준 방향을 본 채 뒷걸음(×0.8), 옆걸음 = 오른쪽 +30°/왼쪽 −45°. 빠르게 돌려도 한계+20°(`aimTwistHardMargin`)는 강제. 스프린트/무기 꺼내는 중(총이 몸 방향으로 내려감)엔 적용하지 않는다. 치료·소생 중에도 제자리 회전.
    - **봇도 같은 규칙**(2026-10-06, `SurvivorBot.UpdateFacing`): 봇의 총은 목표 또는 리더가 보는 방향을 따라가는데 몸은 이동/목표 방향만 봐서 팔만 비틀리던 문제. 목표 방향 → 한계(같은 프리팹의 `PlayerController` 값) 적용 → 하드 클램프를 공용 정적 함수(`PlayerController.GunYaw/LimitTwist/ClampTwist`)로 같이 쓴다. 따라갈 때 리더 시선과 이동 방향이 크게 다르면 조준 방향을 본 채 옆걸음/뒷걸음. 스프린트·꺼내는 중·총을 집어넣은 동안(소생/치료)은 제외. `DevTools.Bots` 에 body/gun/twist 표시
- `ThirdPersonCamera`: 기본(거리 3.4, 어깨 0.75, FOV 65, 시야 거리 = 씬 안개로 계산 — 6장 "렌더링") ↔ **어깨 너머 조준**(2026-10-07 사용자 요청 "어깨 뒤에 딱 붙어서 그 너머로": `otsDistance` 0.8 · `otsShoulder` 0.42 · `otsHeight` −0.08 · `otsFov` 46, 이전 2.1·0.85·0.15·50 — 필드 이름을 바꿔 씬에 저장된 옛 값을 버렸다) 블렌드, SphereCast 벽 충돌. 카메라를 가리는 캐릭터는 **디더 반투명**(아래), 벽에 밀린 카메라가 내 가슴~머리 0.35m 안으로 붙으면 내 캐릭터도 반투명(`selfFadeDistance`)
  - 조준점은 마우스 광선(`LookPosition/LookRotation` = 리그 위치·회전)으로 잡는다 — transform 은 조준경 시점에서 총을 따라가므로
  - **조준경 1인칭 시점** (2026-10-07, `ScopeView`, 카메라에 `ThirdPersonCamera.Awake` 가 붙임, 실행 순서 130 = WeaponHandler·SurvivorModel 뒤): `WeaponData.scoped` 무기를 조준하면 0.18초에 걸쳐 카메라가 총 모델의 조준경 눈 위치(`scopeEye`, 총 로컬)로 옮겨 가고 **시선 = 조준 피벗 회전**(총구 방향) → 총은 여전히 드래그로 마우스 조준점을 따라가므로 시야도 같은 관성으로 따라오고 반동·숨쉬기 흔들림·이동 보빙이 그대로 보인다. FOV 는 로그 보간으로 `scopeFov`(헌팅 라이플 11°), 감도 × scopeFov/otsFov(0.24), 내 캐릭터는 빠르게 디더로 지움(`FadeSelf`), 화면은 검은 테두리 + 듀플렉스 십자선(코드로 만든 1024² 텍스처, HUD 아래 캔버스), HUD 총구 레티클은 숨김. 재장전·꺼내기·스프린트·다운이면 0.12초에 나온다. 조준 광선의 시작 = 눈 위치
    - **PiP 렌즈** (2026-10-10 사용자 요청 "카메라 자체 줌은 최소화하고 저격 스코프 화면만 줌인", `WeaponData.scopeLensRadius > 0`): 본 카메라는 `ScopeView.mainFov` 40° 로 조금만 줌(예전엔 scopeFov 11° 로 화면 전체 줌 + 검은 테두리 덮개) — 확대는 렌즈 안에서만. 조준경 앞끝(`scopeFront` + 1cm)의 조준경 카메라가 scopeFov 로 렌더 텍스처(1024², HDR)에 그리고, 조준경 뒤끝(`scopeRear`)에 원판 두 장(렌즈 = 렌더 텍스처 `GameDatabase.scopeLensMaterial`, 십자선·렌즈 그늘·테두리 고리 = `scopeReticleMaterial`, 둘 다 Unlit 양면 에셋 — 빌드에 셰이더 변형 포함)을 총 모델 아래에 붙인다 → 총의 관성·반동·흔들림을 렌즈가 그대로 따라가고, 렌즈 밖으론 조준경 몸통·개머리판·주변이 보통 배율로 보인다. 조준경 카메라는 조준 중에만 켜고 후처리는 끔(렌즈를 그리는 본 카메라가 한 번에 — HDR 텍스처라 밝기가 그대로), 시야 끝·배경·컬링은 본 카메라를 따라감. **팔이 보인다**(2026-10-10 사용자 요청): 내 캐릭터를 지우지 않고 눈앞을 가리는 머리 뼈만 접는다(`ScopeView.keepArms` — Head 뼈 크기 0.0001, 나올 때 되돌림, `ThirdPersonCamera.ScopeFadeSelf` false) → 총을 받친 손·팔뚝이 렌즈 밖에 보이고 머리·머리카락·헬멧은 안 가린다. 휴머노이드 모델이 없거나 keepArms 를 끄면 예전처럼 몸을 지우되 총은 남김(`ScopeKeep` → `OcclusionFader.Request(…, keep)`). 렌즈 데이터가 없는 총은 예전 방식
      - 렌즈 자리·반지름은 `WeaponFactory.ApplyScope` 가 Scope 부품에서 매번 계산(헌팅 = 뒤끝 z 0.20 · 앞끝 0.52 · 반지름 2cm, 눈 8cm 뒤 → 렌즈가 화면 높이의 약 70%), 기존 에셋은 `invoke L4D.EditorTools.WeaponFactory.ApplyScopesNow`(머티리얼도). 확인(2026-10-10): 테스트 야드 23m 표적이 렌즈 안에만 확대·밖은 팀원·건물이 보통 배율(촬영), 십자선 = 탄착(8cm 시차, 예전과 같음), 조준 해제·재장전 시 렌즈 꺼짐. **비용(개발 빌드 1280×720, 오픈 미션 출발 지점·같은 방향, 적 없음, 두 바퀴 번갈아)**: 조준 안 함 6.2/5.3ms(SetPass 188) · PiP + 팔 6.0/5.5ms(SetPass 135, 조준경 카메라 렌더 CPU 1.0ms) · PiP + 몸 지움 6.4/5.7ms · 예전 방식(전체 줌) 4.4/4.5ms(SetPass 93) → PiP 는 예전 방식보다 약 1.2~1.5ms 무겁고 조준 안 할 때와는 비슷(본 카메라가 40° 로 좁아진 만큼 상쇄), 팔 남기기는 차이 없음(오히려 페이드 머티리얼 교체가 없어 0.2~0.4ms 가벼움). 같은 시점 에디터 드로우콜: 조준 안 함 1,149 · PiP + 팔 555 · PiP + 몸 지움 545 · 예전 방식 291. 비교 `DevTools.ScopeMode pip|legacy[,arms|noarms]`. `DevTools.Scope` 에 pip lensFov·lensCam
    - 지정: 헌팅 라이플(프리미티브 조준경). `WeaponFactory.ApplyScope` 가 모델의 `Scope` 부품 뒤 끝 8cm 뒤를 눈 위치로 매번 계산(헌팅 = (0, 0.085, 0.12)), 처음 계산할 때만 `scoped = true`(인스펙터에서 끈 값 유지). 다른 총도 인스펙터에서 `scoped` + `scopeEye` 를 넣으면 된다(GSR 에도 조준경 모델이 있지만 기본은 꺼짐)
    - 확인: 37m 표적 촬영, `DevTools.Probe` 로 십자선 지점과 실제 탄착 43m 에서 0.2m 안, `DevTools.Scope`
  - **가리는 캐릭터 반투명** (2026-10-06, `OcclusionFader` + 셰이더 그래프 `L4D/CharacterOcclusionFade`): 카메라 → 플레이어의 머리/가슴/발 세 줄(캡슐 r0.35)과 카메라 앞 1.1m 구에 걸린 캐릭터(체력 컴포넌트 루트)를 거리에 따라 불투명도 0.18(붙음)~0.5(2.2m) 로, 초당 5 속도로 서서히. 이전엔 `forceRenderingOff` 로 갑자기 사라졌다(콜라이더가 모델보다 작아 머리 한 줄만 보면 다리를 가리는 팀원도 놓쳤음)
    - 그래프: URP Lit(메탈릭, 양면, 알파 클립) + URP Lit 과 같은 이름의 속성(`_BaseMap/_BaseColor/_BumpMap/_BumpScale/_MetallicGlossMap/_Metallic/_Smoothness/_OcclusionMap/_OcclusionStrength/_EmissionMap/_EmissionColor/_Cutoff`) + `_BaseTiling/_BaseOffset`, `_UseMetallicMap`, `_UseCutoff`, `_UseAlpha`(원본 표면 모드), `_Fade` → 알파 = 원본 알파 × `_Fade` → **Dither** 노드 → 클립 0 (화면 도어 투명: 정렬 문제 없음, 깊이 유지)
    - 런타임: 평소엔 원래 머티리얼 그대로. 가릴 때만 원본(URP Lit/Simple Lit/Complex Lit)마다 페이드 머티리얼을 하나 만들어(`CopyPropertiesFromMaterial` + 타일링/모드/금속맵/발광 키워드 보정) 바꿔 끼우고, 투명도는 렌더러별 `MaterialPropertyBlock._Fade`(같은 모델을 쓰는 다른 캐릭터에 번지지 않음). 다 돌아오면 원래 머티리얼로 되돌리고 원래 블록이 없던 렌더러는 블록을 지운다(SRP 배처). 지원 안 하는 셰이더(파티클·언릿·손전등 빛줄기)는 0.5 아래에서 렌더링만 끈다. 0.5초마다 렌더러를 다시 모아 무기 교체를 따라간다
    - 셰이더는 `GameDatabase.occlusionFadeShader` 로 참조(빌드 포함, `L4DSceneBuilder.AssignShaders` 가 씬 빌드 때 / `invoke L4D.EditorTools.L4DSceneBuilder.AssignShadersNow` 로 DB 에만). 확인: `DevTools.Occlusion`(반투명 중인 캐릭터·fade·지원 안 되는 렌더러 수 + 지금 걸리는 콜라이더) `GetAimPoint`는 크로스헤어가 가리키는 월드 지점을 준다.

### 캐릭터 모델 (2026-10-03, `SurvivorModel` · `CharacterModelFactory`)
- 생존자 표현 = 외부 VRChat 아바타. 슬롯별 `GameDatabase.survivorModels`: **0 하진 = ENO 검정, 1 도윤 = Rastachka, 2 미아 = ENO 멀티캠(야간투시 헬멧), 3 카터 = Rastachka**. `Survivor.ApplySlot` 이 모든 피어에서 같은 모델을 입힌다. 프리미티브 몸은 렌더러만 끈다(`renderer.enabled`, 카메라 가림 처리의 `forceRenderingOff` 와 충돌하지 않게). 콜라이더(CharacterController)·조준 피벗·아이템·손전등은 그대로 → 게임 규칙 불변. DB 가 비면 프리미티브로 돌아간다
- 모델 프리팹(Generated/Prefabs/Characters): `CharacterModelFactory` 가 ENO 는 `_ENO3D.unity`/ALTGEAR 씬에 배치된 ENOA 인스턴스를 복제(씬의 머티리얼/옷 설정 유지), Rastachka 는 프리팹에서 만든다. 손에 들 총·권총·슬링·칼, FinalIK·VRChat·오디오·카메라·콜라이더·파티클은 떼고 루트 Animator(꺼진 상태, 휴머노이드 아바타용) 만 남김. 원본 안을 가리키는 Unity 컨스트레인트(장비 피스톤 등)는 유지
- **클립 애니메이션** (2026-10-06, `SurvivorAnimator` + `SurvivorModel`): DB 에 `survivorAnims`(SurvivorAnimSet)가 있으면 아래 절차 애니 대신 클립으로 움직이고, 그 위에 절차 보정을 덮는다. 없으면(또는 `DevTools.AnimMode procedural`) 아래 절차 애니 그대로
  - 원본: **Kevin Iglesias Human Basic Motions FREE 2.4 남성판**(2026-10-07 사용자가 비교 후 선택, Asset Store 표준 EULA — 상업 가능·재판매 금지·공개 저장소 금지) — 대기·**걷기/달리기 8방향**·스프린트(앞)·낙하(공중 루프). 앉아 대기/걷기는 Kevin 무료판에 없어 Quaternius UAL(CC0) 클립. 이전 기본이던 Quaternius 는 앞쪽 이동뿐이었다. Mixamo 는 로그인이 필요해 쓰지 않음
  - **8방향**(`SurvivorAnimSet.walkDirs/jogDirs`, 앞부터 시계 방향 45°씩): 몸 기준 이동 방향(`SurvivorModel._moveAngle`, 0.1초 평활)의 이웃한 두 방향 클립을 각도 비율로 섞는다. 클립마다 그 방향으로 디딘 발이 밀리는 속도를 모델에 입혀 다시 재고(하진: 걷기 2.2 / 달리기 4.2~4.4 m/s), 위상 기준 = 왼발이 그 방향으로 가장 나간 시점. 8방향 세트에선 다리 비틀기·거꾸로 재생을 하지 않고, **스프린트 클립은 스프린트 상태로만** 고른다(속도로 섞으면 달리기 클립(4.2)보다 빠른 5.2 m/s 옆걸음에 앞으로 뛰는 다리가 55% 섞여 미끄러졌다 → 달리기 클립을 1.2배속). 빌더는 방향마다 그 방향을 앞으로 돌려 놓고 재며 이동 방향 오차(travel)를 로그에 남긴다(전부 0°)
  - `SurvivorAnimator`(모델당 PlayableGraph, 수동 평가, 각 피어 로컬): 레이어 0 = 이동 믹서(속도 구간 대기→걷기→조깅→스프린트, 앉기 비율로 앉은 클립, 공중 비율로 점프 루프), 레이어 1 = **무기 팔 클립**(AvatarMask 팔·손가락, 유지 ↔ 재장전 진행도). 걸음 클립은 **위상 하나를 공유**(빌더가 잰 "왼발이 가장 앞" 위상으로 정렬)하고 `실제 속도 / (클립 속도 × 길이)` 로 진행. 클립 속도는 시작할 때 **그 모델에 클립을 적용해 다시 잰다**(디딘 발 = 두 발 중 낮은 쪽이 뒤로 밀리는 속도의 70 백분위, 아바타별 캐시: 하진 걷기 1.14/조깅 5.92/스프린트 7.44/앉아 0.79 m/s — 휴머노이드 리타겟은 모델 비율마다 보폭이 달라 마네킹 값으로는 미끄러졌다). 위상이 0/0.5 를 지날 때 발소리(`SurvivorAudio`)
  - `SurvivorModel` 프레임 순서: 그래프 평가 → **다리 방향 비틀기**(옆/비스듬히 = 골반을 이동 방향으로 최대 90°, 척추로 되돌려 상체는 조준 유지 / 뒤로 = 클립 거꾸로 + 다리는 이동 반대 방향, 115°/95° 히스테리시스) → (동작 클립이 없을 때) 다운·사망·제압·파쿠르는 그 비율만큼 **바인드 자세로 섞어** 기존 절차 자세 → 발 지면 보정(동작 클립 중엔 끔)(발 밑 레이 → 계단/경사만큼 발 올리고 낮은 쪽만큼 골반 내림) → 골반·척추 조준 비틀기(클립 중엔 걸음 바운스·앉기 낮춤 없음, 관성 기울기 절반) → 다리 IK(클립 발 + 지면 + **발 고정**) → 조준 피벗 → 팔 IK
  - **차분한 걸음 값은 세트별**(`SurvivorAnimSet.overrideGait` + `gait`, 없으면 `SurvivorModel` Clip Gait 컴포넌트 값 = 아래 Quaternius 용). **Kevin**: grounded 0(걷기 안 섞음)·hipBobKeep 0.5·hipDipKeep 0.7·movingCrouch 0.03·footLiftKeep 1·upperBodyCalm 0.6·gunSteady 0.7 — 원본이 이미 낮게 움직여 Quaternius 값을 그대로 걸면 오히려 미끄러졌다(달리기 0.27→1.15 m/s). 측정(실시간, `FootSlip`): 디딘 발 미끄러짐 달리기 0.23 / 스프린트 0.25 / 옆걸음 0.22 / 비스듬히 0.20 / 뒷걸음 0.53 / 걷기 0.27 / 앉기 0.20 m/s, 골반 흔들림 달리기 1.1cm, 두 발 뜸 달리기 21%·옆걸음 24%·스프린트 46%. (같은 조건 Quaternius+보정: 달리기 0.86, 스프린트 ~1.6) `DevTools.Gait 값들` 로 실행 중 조정(컴포넌트 값 사용), `Gait set` 으로 세트 값 복귀
  - **차분한 걸음 (Quaternius 용 컴포넌트 값)**(2026-10-06 — "경박하다/통통 튄다"는 피드백으로 두 번 강화): ① 걷기↔조깅 기준 속도를 조깅×1.7 로 올려 달리기(5.2 m/s)를 걷기 55% + 조깅 45% 로 섞고, 스프린트 클립은 속도가 아니라 **스프린트 상태**로 고른다(조깅·스프린트를 속도로 섞으면 체공이 늘었다) ② 골반 높이를 0.45초 평균 쪽으로: 위로 튀는 건 20%, 디딜 때 꺼지는 건 50% 만 남김 ③ 이동 중 골반 8cm 낮춤(발은 클립 위치로 IK → 무릎이 굽은 낮은 자세. ②에서 꺼짐을 누른 만큼 다리가 펴지므로 이 여유가 없으면 디딘 발이 끌린다) ④ 스윙 발이 4cm 위로 드는 부분만 35% 로(원래 낮은 걷기 스윙까지 줄이면 발을 끈다) ⑤ 척추·목·머리 회전을 0.35초 평균 쪽으로 80% 거름(평균 기울기는 유지) ⑥ **총(조준 피벗) 높이**를 0.15초 평균 쪽으로 75% 거름(손은 총을 따라감). 대기→걷기 구간은 대기 비율만큼 보폭이 줄어든 것으로 위상을 계산(안 그러면 고정된 발과 클립 발이 벌어져 풀 때 휙 끌림)
    - 측정(원본 클립 → 차분한 걸음): 골반 흔들림 달리기 8.1→1.8cm, 스프린트 5.7→2.3, 걷기 2.6→0.8 / 총 높이 흔들림 달리기 8.2→0.9cm / 두 발이 다 뜬 시간 걷기 38→6%, 달리기 61→32%, 스프린트 52→29%. 디딘 발은 고정(프레임 로그 v=0)이고 `plantedSlip` 증가분은 낮게 내려오는 착지 직전 발. `DevTools.AnimMode raw` 로 원본 비교, `DevTools.Gait g,bob,crouch,lift,calm[,dip,gun]` 으로 실행 중 조정
  - **발 고정**: 걸음 위상의 디딤 구간(왼발 0.92~0.5, 오른발 +0.5)에서 클립 발이 낮으면(바닥 발목 높이 +12cm) 그 자리에 묶고, 구간 끝·들림(+16cm)·늘어남(35cm)이면 0.1초에 걸쳐 클립 발로 돌아간다. 달리기 클립은 착지 순간 발이 아직 앞으로 미끄러지는데 닿는 즉시 묶는다. 디딘 발 미끄러짐(`DevTools.FootSlip`, m/s, 절차→클립): 걷기 1.15→0.28, 조깅 2.10→0.51, 스프린트 3.20→1.62, 앉기 1.44→0.41, 옆걸음 2.30→0.94, 뒷걸음 1.99→0.29
  - **무기 팔 클립**(`WeaponData.arms` = `WeaponArmPose`): 무기마다 `Arms_<무기>_Hold`(근접 포함 8개) + 총은 `Arms_<무기>_Reload`(재장전 길이, 샷건은 한 발 주기). 손가락 모양·손 위치·팔꿈치 꺾임·손바닥 방향을 클립이 정한다. 빌더가 기준 모델(하진/ENO)에 클립을 적용해 손바닥 중심·손가락 방향·손바닥 법선·팔꿈치를 **총 모델 로컬**과 **몸(가슴 위치 + 가슴이 바인드에서 돈 만큼 돌린 몸 방향) 좌표** 두 가지로 구워 둔다(재장전은 25 표본 + 표본별 "총 기준 비율" — 탄창 주머니 구간은 몸 기준). 런타임은 손가락 = 팔 레이어 클립 그대로, 손 = 구운 목표로 IK → 총이 조준 관성·반동·밀치기·근접 휘두르기·재장전 기울기로 움직여도 손이 붙어 따라간다
    - 처음 생성 규칙(빌더 코드): 오른손 = 손잡이 감싸고 검지는 방아쇠 / 왼손 = 소총·SMG 총열 덮개 받침, 샷건 펌프 감싸기, 권총 쥔 손 감싸기, 근접 양손 자루, 마체테 빈손은 가슴 앞. 재장전(탄창 무기): 덮개 → 탄창 → 빼서 내림 → 왼쪽 허리 주머니 → 새 탄창 → 60% 삽입(총의 탄창 끼움과 같은 시점) → 툭 → 덮개 / 권총: + 슬라이드 당김 / 샷건: 구멍 → 주머니 → 구멍 아래 → 밀어 넣음. 탄창 삽입구는 손잡이 사이를 보간한 추정 위치
    - 재장전 중 총은 오른쪽으로 24° 굴리고 총구를 10° 내린다(`WeaponHandler`, 샷건 0.8·권총 0.5 배). 원격 피어도 재장전 시작/탄 넣음 시각으로 진행도를 잰다
  - 확인: `DevTools.Anim [이름]`(가중치·위상·클립 속도·다리 비틀기·절차 비율·팔 레이어·발 고정·재장전 왼손) · `View`(자세 확인 카메라) · `FootSlip`/`FootSlipResult`/`FootLog` · `AnimMode clip|procedural`
  - **이동 클립 세트 후보 비교** (2026-10-07, `SurvivorAnimationCandidates.cs` — 사용자가 비교 페이지를 보고 **Kevin 남성**을 골랐다, `DefaultCandidate`): `Build Survivor Animations` 가 기본 세트 다음에 후보 세트를 만들어 `GameDatabase.survivorAnimCandidates`(기본 포함 7개) 에 넣는다 → `Generated/Data/AnimSets/<id>.asset`. 개발 중 **F8 / Shift+F8** = 내 화면 모든 생존자의 세트 순환(토스트), `DevTools.AnimSet [번호|이름|next|default]`. 각 피어 로컬(복제 안 함), 기본값은 `survivorAnims`
    - 후보: Kevin Iglesias 남/여(Human Basic Motions FREE, 수작업, 원본 걷기 2 / 달리기 4 / 스프린트 6 m/s, 앉기 없음) · KayKit 기본/소총(CC0, 캐주얼 과장 동작, 앉기 없음 — Sneaking 은 발끝 걸음, Crouching 은 숙인 달리기) · CMU 모션캡처 35번/16번(RancidMilk FBX, 실제 사람, 달리기가 2.7~3.7 m/s 조깅이라 게임 속도에서 아직 미끄러짐). 빠진 동작(앉기·대기·점프)은 Quaternius 클립
    - 팩 정의(`Pack`): 뼈 이름 매핑으로 휴머노이드 아바타를 직접 만든다. **아바타 기준 자세가 틀리면 다른 모델에 입혔을 때 다리 앞뒤가 뒤집힌다**(뒷걸음질) — `MeasureOn 클립FBX,클립` 으로 하진에 입혀 이동 방향(travel 0° 정상, 180° 뒤집힘)을 확인. Kevin = 애니 FBX 바인드 자세가 T 자세가 아니라 원본처럼 `HumanM/F_Model` 아바타 복사(원본 .meta 유지, `keepAvatar`) / KayKit = -Z 를 보는 리그(뼈 회전이 전부 0)라 그대로면 다리 앞뒤만 거울처럼 뒤집힌다 → `T-Pose` 테이크 첫 프레임을 기준 자세로, 아마추어(Rig_Medium)를 기준 자세에서 Y 180° 돌리고 클립 `rotationOffset` 180° 로 되돌림. 편집 모드 샘플링(`MeasureOn`)은 rotationOffset 을 적용하지 않아 여전히 180° 로 나오지만 게임(Playable)에선 정상(원본 그대로 디딘 발 미끄러짐 0.2~0.7 m/s)
    - 모션캡처(`rootMotion`): CMU FBX 는 TimeMode 가 30fps drop-frame(7)이라 Unity 가 1fps 로 읽었다 → 풀어 둔 FBX 만 6(30fps)으로 고침(`scratchpad fbxinfo.py --fix`, 원본 zip 그대로). 루트 이동·회전은 추출해 버리고 높이는 발 기준(원본 높이면 발이 뜸), 한 테이크에서 자세·속도가 가장 잘 이어지는 구간을 자동으로 잘라 루프(`FindLoop`, 앞 15%·뒤 10% 제외, 0.55~2.8초). `AnalyzePack cmu [파일]` 로 테이크별 루프 구간·속도·이동 방향을 보고 골랐다(139번 피험자는 몸이 진행 방향에서 돌아가 있고 대기는 다리가 꼬여 제외)
    - `SurvivorAnimSet.Loco.cycles` = 클립 한 바퀴의 걸음 주기 수(왼발 앞뒤 움직임의 DFT 기본 주파수 1~4). 위상은 주기 단위라 여러 주기 루프도 같은 위상으로 섞인다. 측정은 다리 0.5~1.5m 밖이면 다리 0.85m 기준으로 환산(센티미터 뼈대·치비 마네킹)
    - 비교 영상: `DevTools.AnimDemo 폴더,프레임,x,y,z,yaw[,세트들(1;3)][,동작들(idle;walk;run;sprint;crouch)][,카메라 x;y;z]` — `Time.captureFramerate` 30 으로 게임 시각을 고정하고 HUD 를 끈 채 세트 × 동작마다 같은 직선을 걸어 화면 가운데를 JPG 로(+ `stats.txt` 발 미끄러짐/골반 흔들림), 진행은 `AnimDemoStatus`. 테스트 야드 레인 `-6,0.05,-26` yaw 0. 원본 그대로 비교하려면 먼저 `AnimMode raw`
    - 원본 보관: `ThirdParty/KayKit/`(zip), `ThirdParty/CMU_RancidMilk/`(463MB zip, gitignore), `ThirdParty/KevinIglesias/`(.unitypackage — Asset Store EULA 라 공개 저장소 금지). 비교 페이지: https://claude.ai/artifact/MdBwfMdLihomv3TLiMk4J5
- 절차 애니(`SurvivorModel`, 실행 순서 120, 클립이 없을 때와 다운·사망·제압·파쿠르): 매 프레임 **바인드 자세 복원**(휴머노이드 뼈 + 골반 조상 — HumanPoseHandler 가 `Armature/root` 같은 비휴머노이드 뼈를 건드리기 때문) → 골반 높이/기울기(앉기 0.36m, 걸음 바운스, 가속도 기울기, 다운 = 주저앉아 뒤로, 사망 = 옆으로, 헌터 제압 = 등을 대고) → 척추·목·머리 **월드 축 FK**(총구 좌우 각도의 70% 를 상체가, 위아래는 상체+머리) → **다리 2본 IK**(발 목표 = 엉덩이 밑 바닥 + 이동 방향 보폭 −cos, 들어올림 sin, 주기 0.9+0.12×속도 Hz) → 조준 피벗을 모델 오른쪽 어깨 관절로 옮김(`shoulderToPivot` = 0, 아래 "총 정렬") → **팔 2본 IK**(총 GripR/GripL, 아이템 = 조준 피벗 앞, 소생 = 팀원 양 어깨, 제압 = 얼굴 막기, 없으면 내림) + 손 방향(손가락/손바닥 법선) 맞춤. 손가락 쥔/편 자세는 초기화 때 머슬(`HumanPoseHandler`)로 한 번 계산
  - 머슬로 몸을 움직이지 않는 이유: 척추 머슬을 바꾸면 무게중심 보정 때문에 발이 20cm 미끄러지고, 머슬 부호가 리그마다 직관과 반대(다리 Front-Back 은 감소 = 앞). 월드 축 FK + IK 는 리그의 본 축과 무관
- 총: 돌격소총 = **GSR**(ENO 의 소총), SMG = **TKB-19**(Rastachka 의 불펍). 무기 규약대로 +Z 총구 / 원점 = 개머리 끝 / y = 총열. GSR 은 원본 VRChat 클립 경로(`VFX_RIFLEVerKa_root/VFX_RIFLE/...`)를 살린 계층 + 생성한 `GSR_Gun.controller`: 사격 = `gac_boltfired`(볼트 후퇴), 재장전 시작 = `gac_mag_ejectmag`(탄창 숨김, MagIn 까지 유지) → 60% = `gac_mag_inserted` → 끝 = 장전 손잡이 당김/놓음(×6/×4 배속). 탄피·떨어지는 탄창 파티클은 방출량 0 + `GunAnimator` 가 이벤트마다 `Emit(1)`. `WeaponModel.PlayFlash/Reload*` 에서 부르므로 원격 피어도 총성/재장전 소리와 같은 시점에 재생. TKB-19 는 VRChat 컨스트레인트를 떼어 저장 자세로 굳힌 정적 모델(장전 손잡이·볼트 뼈만 `GunReloadRig` 가 움직임 — 아래 "SMG(TKB-19) 장전 손잡이")
- **권총 = GRAVE 18 REV** (2026-10-08 사용자 요청, `CharacterModelFactory.BuildGravePistol`, 메뉴 `Build Character Models` 또는 `invoke L4D.EditorTools.CharacterModelFactory.BuildPistolNow`): 원본 축 +x 총구 / +z 왼쪽 → Y −90° 로 무기 규약, 원점 = 슬라이드 뒤 끝, y 0 = 총열(약실의 9mm 탄 높이). 총구 = 슬라이드 앞(총 길이 18.4cm). 총열 앞의 VL617(라이트 겸 보정기, 원본 프리팹에서 켜진 상태 — 총이 34cm 로 길어짐)은 2026-10-08 사용자 요청으로 뺀다. 탄창 = **짧은 탄창 `Short MAG`**(15발에 맞춤, 원본 기본인 긴 탄창은 뺌), 손잡이 소켓 = 탄창 축 가운데. 없으면 프리미티브 권총
  - **슬라이드 = 몸통(`GRAVE.001`, 뼈 없는 스킨드 메시)의 블렌드 셰이프 `SLIDE`**(무게 100 = 4.17cm 뒤로) — `GunReloadRig`(손잡이 없이 `blendTarget/pullShape/travel`)가 재장전 시점(`WeaponArmPose.charge` = 기본 0.79/0.79/0.87/0.92, 전술 0.84/0.84/0.91/0.95)으로 셰이프 무게를 움직인다. 팔 클립의 슬라이드 키(`SurvivorAnimationBuilder.SlideKeys`)는 **실제 슬라이드 자리(셰이프로 움직이는 정점 바운즈)에서 손바닥을 윗면 뒤쪽에 대고 슬라이드가 움직이는 거리(4.17cm)만큼 같은 곡선으로 당긴다** → 손과 슬라이드가 함께 가고, 놓으면 슬라이드가 튀어 돌아가며 그 순간 장전 끝 소리. 사격할 때마다 슬라이드가 0.09초 왕복 + 방아쇠 셰이프(`Trigger`, `cycleOnFire` — `WeaponModel.PlayFlash` 에서 원격 피어도). `LOCK`(슬라이드 멈치)·`FULL`(연발 선택) 셰이프는 0
  - 탄창 넣기는 탄창 축(손잡이 각도로 기운 축, 밑면·윗면 정점 가운데 — `PistolGeo`)을 따라 밑면 아래에서 밀어 올린다. 기본 재장전(탄입대 벨트 없음 = 남은 탄 버림)은 시작하자마자 끼운 탄창이 빠져 떨어지고(오른손 기준 소품 0.04~0.07 → 물리 사본), 새 탄창 = 실제 탄창 메시를 구운 소품(`ReloadProp_GraveMag`)
  - 팔 클립 셋 다시 만들기(총 모델을 바꿨을 때): `invoke L4D.EditorTools.SurvivorAnimationBuilder.RegenerateArms Pistol`(Hold·Reload·ReloadTac, 원본 `AssetBackups/ArmClips/`) → `invoke L4D.EditorTools.ReloadPropFactory.RunNow reset:Pistol`(소품). 진단 `CharacterModelFactory.ProbeMesh 프리팹[,렌더러]`(렌더러·연결된 덩어리) · `ProbeBlend 프리팹,렌더러`(셰이프별 움직이는 정점·거리)
  - 확인(2026-10-08): 쥔 자세 양쪽, 기본 재장전 진행도별(탄창 축 끼움·슬라이드 잡기/당김/놓음, 당긴 동안 총열이 드러남), 전술 재장전, 느린 시간으로 사격 슬라이드 왕복, 실시간 소리(탄창 뺌 0 → 끼움 0.97 → 슬라이드 놓음 1.40초)·5/30 → 15/15·떨어진 탄창이 바닥에, 빌드 클라이언트(Rastachka)에서 슬라이드 당김
- **총 정렬 = 오른쪽 어깨 관절 기준** (2026-10-07, 사용자 요청 "모든 총의 정렬 기준을 오른쪽 어깨로", `Editor/GunAlignment.cs`): 조준 피벗 = 오른쪽 어깨 관절 그대로(`SurvivorModel/HumanNpcModel.shoulderToPivot` = 0 — 조준할 때도 이 점을 중심으로 돈다). 총의 `holdOffset`(피벗 기준): 좌우 0 = **총열이 오른쪽 어깨와 같은 세로면**, 긴 총(SMG·샷건·소총·헌팅)은 모두 개머리 끝을 같은 자리(어깨 관절 10cm 아래·9cm 앞, `LongGunStock`), 권총은 어깨 선 그대로 팔을 뻗은 앞(13cm 아래·47cm 앞). 근접무기는 총이 아니라 예전 월드 자리를 유지하도록 보정. **규칙이라 WeaponFactory 가 매 빌드 덮어쓴다**(무기 스탯 프리셋과 다름)
  - 이전: 피벗 = 어깨 관절 + (-0.05,-0.03,0.05)(가슴 쪽 5cm), 총마다 holdOffset 이 달랐다(권총은 14cm 더 안쪽). 바꿀 때 `GunAlignment.Migrate`(한 번, `invoke L4D.EditorTools.GunAlignment.MigrateNow`): 총이 옮겨지는 만큼(권총 19cm, 긴 총 7~8cm 오른쪽) **무기 팔 클립의 손 위치를 같이 옮기고**(`SurvivorAnimationBuilder.ShiftArmClips` — 손가락·손 방향은 그대로, 팔 머슬만 IK 로 다시, 구운 gunWeight 만큼 = 탄창 주머니 구간은 그대로, 원본 `AssetBackups/GunAlign_<시각>/`) → 생존자·인간형 적 프리팹 → 손 자세 다시 굽기. 결과: 오른손 총 기준 위치는 예전과 0.1mm 안, 왼손은 권총·샷건 같고 소총만 1.4cm 짧음(오른쪽으로 옮겨져 팔이 덜 닿음). 위에서 본 촬영으로 총열 선 = 오른쪽 어깨 관절 확인
  - 정렬 값을 다시 바꾸려면 `GunAlignment` 상수를 고치고 `MigrateNow` (팔 클립 손도 같이 옮겨진다)
- 갱신: 메뉴 `L4DLike/Build Character Models`(모델·총 프리팹 + WeaponData + DB + 생존자 네트워크 프리팹). 씬 빌드는 이미 있는 프리팹을 그대로 쓴다. 모델·총을 바꾸면 `Build Survivor Animations` 도 다시(무기 팔 클립을 기준 모델·총에 다시 굽는다). 무기 픽업은 씬 빌드 때 모델이 구워지므로 총 모델을 바꾸면 씬도 다시 빌드. 생존자 프리팹이 바뀌면 플레이어 빌드도 다시(네트워크 프리팹 해시)
- 처음 플레이 시 새 셰이더 변형이 비동기 컴파일되는 몇 초 동안 모델이 청록색으로 보일 수 있다(에디터 한정)

### 무기 · 드래그 관성 (`WeaponHandler`)
- 총구 피벗(오른쪽 어깨)이 조준점을 `Mathf.SmoothDampAngle(yaw/pitch, aimSmoothTime, maxAimSpeed)`로 추종한다. 조준 중 ×0.7, 달리기 +60%, 앉기 ×0.85, 공중 ×1.4, × **팔 스테미나 관성 배율**.
- **팔 스테미나** (2026-10-10 사용자 요청, `WeaponHandler` "Arm Stamina", 소유자 로컬 — 복제 안 함, 봇도 같은 규칙): 0~1. 관성(SmoothTime) 배율 = lerp(`armInertiaMax` 2, `armInertiaMin` 0.7, 스테미나) — 가득 = 무기 값의 0.7배, 줄어든 만큼 정비례로 강해져 0 = 두 배(같은 날 사용자 요청 "전반적으로, 특히 가장 심한 상태에서 강화"로 처음 0.5~1 에서 올림)
  - 소모: 조준점(총을 내리기 전 목표 방향)이 `armFreeSpeed` 40°/s 보다 빠르게 움직이면 (넘은 각도 × `armDrainPerDegree` 0.0004 × (1 + 속도/`armDrainSpeedRef` 300)) — 빠르고 크게 움직일수록 많이, 미세 조정은 0. 총을 내린 동안·집어넣은 동안은 소모 없음, 한 프레임 45° 넘는 끊김(순간이동·관전 전환)은 무시. 회복: 소모가 `armRegenDelay` 0.6초 없으면 `armRegenRate` 0.35/초. 측정: 아주 빠르게 계속 돌리면 초당 0.7~0.8 소모(약 1.3초에 0), 느린 회전 처짐이 배율에 정비례(SMG 같은 회전: 처음 값 0.5 → 1.6~1.8° / 1.0 → 3.7°, 강화 후 0.7 → 2.0~2.4° / 1.93 → 6.5°)
  - **저격소총**(`WeaponData.steadyWhenStill` + `aimHoldStaminaDrain` 0.16/초 — 헌팅 라이플, 프리셋 + `invoke L4D.EditorTools.WeaponFactory.ApplySniperNow`): ① 가만히 있으면(이동 < 달리기의 `stillSpeed01` 10%, 땅, 총 안 내림) 흔들림(숨쉬기 sway)·이동 보빙·조준 관성이 없다 — 조준점이 움직인 만큼 총구도 그 프레임에 옮기고(`_steady`, 0.15초에 걸쳐 켬) 반동·남은 처짐은 평소 SmoothDamp 로 돌아온다(반동은 그대로 보임: 쏘면 4° 튀고 끌려 돌아옴) ② 대신 조준(RMB) 중 스테미나 초당 16%(가득에서 약 6초) ③ 0 에 닿으면 "지침" — 흔들림·관성이 다시 생기고 `armExhaustRecover` 30% 까지 회복해야 다시 고정. 확인(2026-10-10): 정지 총구 오차 0.00° · 조준 중 회전 처짐 0.03° · 0% 에서 처짐 0.43°·흔들림 · 29% 지침 유지 / 65% 재고정 · 걸으면 해제(보빙 1.0°)
  - HUD: 레티클 아래 얇은 막대(가득이면 숨김, 조준경 시점이면 화면 가운데 아래) — 흰색 / 30% 아래 주황 / 지침 빨강 / 저격소총 고정 중 하늘색. 확인 `DevTools.ArmStamina [0~1]`(조회·설정, muzzleErr = 총구 실제 방향과 조준점 각도 — 흔들림·반동 포함) · `Report` 의 arm/inertia/steady/armDrain
- **반동은 총구 각도에 직접** 더해지고 같은 드래그로 복귀한다(카메라 킥은 작게 별도).
- 탄은 **총구 방향** 히트스캔이다. 관통(감염자만), 거리 감쇠, 펠릿, 중립 대상(차량)에서는 멈춘다. 총성은 `Noise.Emit` 35m.
- HUD 원형 레티클 = 실제 총구 조준점(크기 = 탄퍼짐). **화면 중앙 고정 크로스헤어는 없다**(2026-10-06 제거): 카메라가 보는 곳이 아니라 총구가 향하는 곳만 표시
- **상호작용 하이라이트** (2026-10-06, `InteractHighlight`, 각 피어 로컬 — 내 생존자의 `Interactor` 가 켬): 바라보는 대상(E 프롬프트) = 금색 외곽선 + 맥박 림 글로우, 근처(2.5m, 바깥 40% 에서 옅어짐)의 줍는 물건(무기·아이템·탄약, `CanInteract` 이고 카메라에서 가려지지 않은 것) = 은은한 하늘색 외곽선. 소진·잠김·소생 대상(팀원)은 없음
  - 그리기: 대상의 메시를 `Graphics.RenderMesh` 로 한 번 더 (씬 오브젝트·원래 머티리얼 변경 없음) — 외곽선 = 뒷면을 법선 방향으로 2.5cm 부풀린 반투명 실루엣, 림 = 가산 프레넬. 읽을 수 있는 메시는 위치별로 법선을 합친 사본(상자 모서리에서도 외곽선이 안 끊김), 읽기 불가는 원본 서브메시, **정적 배칭된 렌더러는 합친 레벨 메시에서 그 렌더러 몫의 서브메시만**(월드 좌표, `MeshRenderer.subMeshStartIndex`) — 그대로 그리면 레벨 전체가 칠해진다. 스킨드 메시는 한 번 구워서
  - 셰이더는 `GameDatabase.highlightOutlineShader/highlightRimShader`(`AssignShaders`). 확인: `DevTools.Highlight`
- 스프레드 = hip/aim 보간 + 연사 블룸(앉기 ×0.75, 공중 ×2). **이동으로는 퍼지지 않는다.**
- **이동 보빙**(2026-09-29 변경): 이동하면 탄퍼짐 대신 총구가 8자로 흔들린다(좌우 sinφ, 상하 sin2φ). `bobPitch` 1.4° / `bobYaw` 1.0° / `bobFrequency` 1.1Hz, 조준 ×0.5, 앉기 ×0.6, 공중 정지. 무기별 `WeaponData.moveBobScale`을 곱한다.

| 무기 | 슬롯 | 피해 | RPM | 탄창/예비 | aimSmoothTime | 특징 |
|---|---|---|---|---|---|---|
| 권총 | 보조 | 36 | 400 반자동 | 15/45 | 0.06 | 보빙 0.7, 모델 GRAVE 18 REV(슬라이드 블렌드 셰이프) |
| TKB-19 (SMG) | 주 | 20 | 900 | 50/150 | 0.09 | 관통 1, 위에 얹는 탄창, 재장전 2.5초(탄창을 들어 올려 던짐 + 장전 손잡이), 쏠 때마다 손잡이 왕복 |
| 펌프 샷건 | 주 | 22×10 | 70 | 8/24 | 0.16 | 1발씩 장전, 경직 |
| GSR (돌격소총) | 주 | 33 | 700 | 30/90 | 0.14 | 관통 2, 재장전 2.6초(새 탄창을 꺼내며 빈 탄창을 떨굼 + 장전 손잡이), 전술 3.75초 |
| 벡터 | 주 | 19 | 1150 | 25/75 | 0.075 | 소음기(총성 소음 14m), 반동 0.55/0.45, 사거리 70 · 감쇠 18m, 모델 KRISS Vector |
| 헌팅 라이플 | 주 | 90 | 240 | 15/45 | 0.22 | 관통 5, 조준경 1인칭(FOV 11), 저격소총(가만히 있으면 흔들림·관성 없음, 조준 중 팔 스테미나 소모) |
| 소방 도끼 | 보조(근접) | 130 | 휘두르기 1.0초 | - | 0.13 | 2.25m·110°·최대 4명, 두 손 |
| 야구방망이 | 보조(근접) | 100 | 0.8초 | - | 0.11 | 2.1m·125°·최대 6명, 두 손 |
| 마체테 | 보조(근접) | 80 | 0.6초 | - | 0.08 | 1.9m·95°·최대 3명, 한 손 |

- `WeaponData` 에셋은 **처음 생성할 때만** 프리셋을 넣는다(인스펙터 튜닝 보존). 코드 프리셋을 바꿨으면 `Reset Weapon Stats`.
- **표시 이름 = 모델 이름** (2026-10-12 사용자 요청): 돌격소총 = `GSR`, SMG = `TKB-19` — 모델에 묶인 규칙이라 `WeaponFactory` 가 매 빌드 넣는다(외부 모델이 없으면 "돌격소총"/"SMG"). 줍기 프롬프트·HUD·처치 피드가 이 이름. 에셋·코드 이름(`AssaultRifle`/`SMG`, `Give rifle|smg`)은 그대로
- **탄약량 = 예비탄 탄창 3개분** (2026-10-08 사용자 요청, `WeaponFactory.ReserveMagazines`): 권총 15/45 · SMG 50/150 · 샷건 8/24 · 돌격소총 **30**/90 · 헌팅 15/45 (이전 15/∞ · 50/650 · 8/56 · 50/360 · 15/150 — 중간에 장탄수 1/3 → 예비탄 1/3 을 거쳐 정함). **권총도 예비탄이 유한**: 탄약 더미가 주무기와 권총을 함께 채우고(`WeaponHandler.NeedsAmmo/RefillAmmo`), 권총 예비탄도 복제(`LoadoutNet.secondaryReserve` — 서버가 클라이언트의 탄약 부족을 판단)·챕터 이월, 봇은 주무기나 권총 예비탄이 절반 아래면 탄약 더미로 간다(`AmmoFraction`). 방탄복 여분 탄창(장탄수 × n)은 권총에도 붙는다. 기존 에셋에 넣은 명령 `invoke L4D.EditorTools.WeaponFactory.ApplyAmmoNow`(같은 값을 다시 넣으므로 여러 번 불러도 안전)
- **재장전 탄약 규칙** (2026-10-07, 사용자 요청): 기본 = **탄창째 교체** — 탄창에 남은 탄은 버리고 예비탄에서 장탄수만큼 소모(18/200 → 50/150). 벨트 `탄입대 벨트`(`BeltAbility.AmmoRetention`)가 있으면 예전처럼 모자란 만큼만(18/200 → 50/168). 샷건 한 발씩·무한 예비탄(권총)은 그대로. 봇은 벨트가 없으면 탄창 20% 아래에서만 한가할 때 재장전(있으면 50%). 원격 피어의 장전 끝 소리는 탄 수가 바뀌기만 하면(줄어들 수도 있음)
- 예비탄 최대치 = 무기 기본 + 방탄복 `extraMagazines` × 장탄수(`WeaponHandler.MaxReserve`, 탄약 더미·무기 줍기·이월이 이 값으로). 방탄복을 벗으면 넘친 예비탄은 잘린다
- **장전 소품** (2026-10-07, `WeaponArmPose.reloadProps` + `ReloadPropDriver`, 각 피어 로컬, SurvivorModel·HumanNpcModel·애니메이션 편집기 공용): 재장전 진행도 구간마다 소품(탄창·산탄)을 손바닥 기준 자리(x 가로, y 손바닥 바깥, z 손가락 방향)에 띄우고, `dropWindow` 구간이 끝나면 물리 사본을 떨어뜨리고(빈 탄창, 8초), `hideMagazine` 구간 동안 총의 탄창 부품(`WeaponModel.magazine`)을 숨긴다. 소품 프리팹은 `ReloadPropFactory`(외부 총은 실제 탄창 메시를 구움, 없으면 프리미티브) → `Generated/Prefabs/Weapons/ReloadProps/`. 무기별 기본값은 비었을 때만(인스펙터·애니메이션 편집기 "장전 소품" 섹션에서 고친 값 보존), `RunNow reset:무기이름` 으로 그 무기만 다시
  - 탄창 소품 자리는 **끼우는 순간(hideMagazine.y)의 구운 왼손 자세에서 거꾸로 계산** → 그 순간 소품이 총의 탄창 자리와 겹친다(`AlignMagProp`, 뺄 때도 같은 손 키라 같은 자리에서 나감). 처음엔 "탄창 길이 절반"으로 어림해 새 탄창이 총 위로 솟았다
- **돌격소총(GSR) 기본 재장전 = 빠른 교체** (2026-10-11 사용자 요청 "새 탄창을 꺼내며 기존 탄창을 떨구는 방식", `SurvivorAnimationBuilder.RifleSpeedReloadKeys` + `ReloadPropFactory.RifleSpeedDefaults`): 2.6초(이전 3.0) — 시작하자마자 끼운 탄창이 빠져 떨어지고(물리 사본, 5~8%) 왼손은 곧장 허리 주머니로(16%) 새 탄창을 잡아(24%) 들어 올려(36%) 탄창 구멍 아래(48%) → 끼움(60%, 소리) → 툭 → 장전 손잡이(아래와 같은 시점 0.73/0.77/0.85/0.9) → 총열 덮개. 소품: 새 탄창 = 왼손 0.22~0.6, 떨군 탄창 = 남은 탄 표시. 전술 재장전(탄입대 벨트, 아래 "Tac")은 그대로 3.75초(재생성 때 시간 배율을 옛/새 길이로 보정 1.4423). 다시 만들기 `invoke L4D.EditorTools.SurvivorAnimationBuilder.RegenerateReload AssaultRifle` → `ReloadPropFactory.RunNow reset:AssaultRifle`. 확인: 진행도별 근접 촬영(떨어지는 탄창·주머니·끼움·손잡이)과 실시간 소리
- **돌격소총(GSR) 전술 재장전 + 장전 손잡이** (2026-10-07, 사용자 요청 — 2026-10-11 부터 기본 재장전은 위 빠른 교체, 이 주머니 방식은 옛 기본): 재장전 3.0초(이전 2.3) — 탄창을 잡아 빼서(14%) **허리 주머니에 넣고**(31~36%, 버리지 않음) 옆 주머니의 새 탄창을 꺼내(45%) 끼운 뒤(60%, 소리) 툭 → 왼손으로 총몸 **왼쪽의 장전 손잡이**(총 기준 (−0.02, 0, 0.45))를 잡아 꺾고(73→77%) 뒤로 당겼다가(→85%, 장전 끝 소리) 놓고 총열 덮개로(96%)
  - 총: `GunReloadRig`(GSR 프리팹, `ReloadPropFactory.LinkReloadRig`) — 원본 VRChat 클립 `gac_charginghandle_pulled` 와 같은 값: 손잡이 뼈 `grytac_GSRcharging_handle` 로컬 y −90°, 커버(`grytac_GSRChargingHandleCover`)·볼트 부모 로컬 y −0.0874m(총 기준 8.7cm 뒤로), 놓으면 스프링처럼 빠르게 돌아오고 손잡이가 접힌다. 시점은 `WeaponArmPose.charge`(x 잡기·y 다 꺾음·z 다 당김·w 접힘 = 0.73/0.77/0.85/0.9, 팔 클립을 새로 만들 때만 덮어씀) — `ReloadPropDriver` 가 손 IK 뒤(총 Animator 뒤)에 진행도로 자세를 정한다. 이 부품이 있으면 총 애니메이터의 재장전 트리거(탄창 숨김·손잡이 툭)는 쓰지 않고(`WeaponModel.Reload*`), 탄창은 `WeaponModel.magazine`(= GMAG20rnAni)으로 손이 빼는 동안 숨긴다(매 프레임 실제 상태와 비교 — 총 Animator 가 다시 켤 수 있음). 장전 끝 소리는 손잡이를 놓는 순간(소유자·원격 모두)
  - 팔 클립: `SurvivorAnimationBuilder.TacticalChargeKeys`(GunReloadRig 가 있는 소총만), 재생성 `invoke L4D.EditorTools.SurvivorAnimationBuilder.RegenerateReload AssaultRifle`(원본 `AssetBackups/ArmClips/`). 재장전 손 자세 표본 25 → 61(짧은 손잡이 동작도 따라가게)
  - 확인: 진행도 14·25·33·47·58·72·76·81·85·88% 왼쪽 근접 촬영(`DevTools.ReloadPose`), 손잡이 꺾임/당김 값, 소리 순서(탄창 뺌 0초 → 끼움 1.81초 → 손잡이 놓음 2.57초)
- **SMG(TKB-19) 장전 손잡이 + 위 탄창 재장전** (2026-10-12 사용자 요청 "TKB-19 의 charging handle 을 당기는 모션"): 총 앞쪽(앞 손잡이 바로 위)의 장전 손잡이 — 원본 VRChat 클립 `blowback`(`Mono9low/Rastachka/project/animation/tkb-19gorgon/`, 손잡이를 다 당긴 자세)과 같은 값으로 손잡이 뼈 `handle` 로컬 z −4.5cm, 안쪽 볼트 `Bone.002` −10cm, `Bone.004` y −3cm·x +10° (`GunReloadRig.slidePulls/slideTurns` = 부품별 이동량, 손이 잡는 자리 `grab` = 왼쪽 날개 뼈 `handle_L`, 꺾이는 `handle` 은 없음). 원본 사격 클립(`gun_shot`)처럼 **쏠 때마다 손잡이·볼트가 0.06초 왕복**(`cycleOnFire`). `ReloadPropFactory.LinkTkbRig` 가 무기 빌드 때 프리팹에 붙인다
  - 기본 재장전 2.5초(이전 2.2, `SurvivorAnimationBuilder.TopMagReloadKeys`): 왼손이 총 왼쪽으로 올라가 위 탄창을 덮어 잡고(12%) 얼굴을 피해 앞·위로 들어 올려(20%) 왼쪽으로 던지고(26% → 물리로 떨어짐, 남은 탄 표시) → 허리 주머니(36%) → 새 탄창(44%) → 위에 눌러 끼움(60%, 소리) → 손잡이 날개를 잡아(73%) 뒤로 당겼다가(75→84%, 장전 끝 소리) 놓고 앞 손잡이로(96%). 소품 `ReloadPropFactory.TopMagDefaults`(새 탄창 0.42~0.6, 던지는 탄창 0.12~0.26, 총 탄창 숨김 0.12~0.6). 이전엔 아래 탄창 기준 키라 손이 위 탄창에 닿지 않았다
  - 전술 재장전(탄입대 벨트) 끝에도 같은 손잡이 당김(0.79/0.82/0.88/0.92 — GSR 과 같은 시점), 3.125초(2.5 × 1.25)
  - 손잡이를 잡는 손은 `SurvivorAnimationBuilder.ChargeHand` 하나(GSR = 꺾인 손잡이 끝을 위에서 덮어 / TKB-19 = 날개를 옆에서 감아, `TkbGripOffset`) — GSR·TKB-19 의 기본·전술 재장전이 같이 쓴다(GSR 키는 예전과 같은 값)
  - 다시 만들기: `invoke L4D.EditorTools.WeaponFactory.BuildAllNow`(손잡이 부품) → `…SurvivorAnimationBuilder.RegenerateReload SMG` → `…RegenerateTactical SMG` → `…ReloadPropFactory.RunNow reset:SMG`(원본 클립은 `AssetBackups/ArmClips/`)
  - 확인(2026-10-12): 진행도별 근접 촬영(탄창 잡기·들어 올림·주머니·끼움·손잡이 잡기/당김/놓음, 오른쪽에서 보면 손잡이 슬롯 안 부품이 뒤로), 실시간 소리(탄창 뺌 0 → 끼움 1.52 → 손잡이 놓음 2.10초)·12/99 → 50/49(기본 = 남은 탄 버림)·던진 탄창이 바닥에, 전술 재장전 손잡이 당김, 느린 연사에서 한 발마다 손잡이 z 0.102→0.057·볼트 −0.097→−0.196 왕복(`DevTools.GunRig`)
- **전술 재장전 (Tac)** (2026-10-08, 사용자 요청): 탄입대 벨트(`BeltAbility.AmmoRetention`)를 차면 재장전이 `Arms_<무기>_ReloadTac.anim`(권총·SMG·돌격소총·헌팅 라이플, 샷건은 한 발씩이라 없음) — **① 허리 옆 주머니에서 새 탄창을 꺼내 ② 손바닥에 쥔 채 끼운 탄창을 손가락으로 잡아 두 탄창을 함께 빼고 ③ 손을 옆으로 옮겨 새 탄창을 끼우고 ④ 뺀 탄창을 허리 주머니에 넣는다.** 시작·끝은 기본 재장전과 같다(권총 슬라이드, GSR 장전 손잡이 당김 — 시점만 뒤로). 벨트가 없으면 기본 재장전
  - 데이터: `WeaponArmPose.tactical`(`ReloadVariant`: clip · samples 61 · props · hideMagazine · charge · insert(끼움 시점 = 소리·총 애니메이션) · timeScale(시간 배율)) + 접근자 `ReloadClip/Props/HideMagazine/Charge/Insert/TimeScale/SampleReload(t, tac)`(없으면 기본 값). 시간 = `reloadTime × timeScale`: 권총 ×1.4(2.24초) · SMG·소총·헌팅 ×1.25(2.75/3.75/3.75초). 끼움: 권총 0.57 · 소총 0.53 · SMG·헌팅 0.62. 소총 손잡이 (0.79, 0.82, 0.88, 0.92)
  - 선택: 소유자가 재장전을 시작할 때 `RetainsAmmo && CanTactical` → `WeaponHandler.TacticalReload`, `LoadoutNet.tactical` 로 복제(원격은 같은 길이·끼움 소리·손잡이 소리 시점). `SurvivorAnimator` 팔 레이어 입력 2 = 전술 클립, `SurvivorModel`(손 자세 표본·소품)·`ReloadPropDriver(…, tac)`·애니메이션 편집기(클립 이름 `_ReloadTac` 이면 전술 소품 미리보기·인스펙터 "소품 (전술)")가 같은 플래그
  - 두 탄창: 총 좌우로 나란히 — 새 탄창 = 손바닥 쪽(왼쪽), 뺀 탄창 = 손가락 쪽(오른쪽), 간격 = 소품 탄창 두께 + 1.2cm(`MagSpacing`, 3~5.5cm). 끼운 탄창을 잡을 때 손은 끼울 때보다 간격만큼 왼쪽. 소품 두 개(둘 다 왼손, `ReloadPropFactory.TacticalProps`): 새 탄창 구간 = 꺼냄 → 끼움, 뺀 탄창(`ReloadProp.spent` = 남은 탄 표시) = 잡음 → 주머니, 총 탄창 숨김 = 잡음 → 끼움. 탄창 자리(`ReloadPropFactory.MagWell`: 총 탄창 부품 바운즈, 없으면 손잡이 부품 "Grip" — 프리미티브 권총)가 있으면 각 소품을 **그 순간의 구운 손 자세에서 거꾸로 계산**해 총 탄창 자리와 겹치게
  - **위에 얹는 탄창(TKB-19 SMG)**: 탄창 부품이 손잡이보다 위면 손바닥을 아래로 덮어 잡고 앞·위로 빼고 눌러 끼운다(위로만 빼면 손이 얼굴을 지났다). 탄창 바운즈는 스킨드 메시를 뼈 × 바인드 포즈로 직접 스키닝해 잰다(`RestVertices` — 렌더러 트랜스폼만 곱하면 TKB-19 탄창이 1.7m 밖으로 나왔다)
  - 빌드: `Build Survivor Animations`/`BakeArmsOnly` 가 클립이 없을 때만 키 규칙(`SurvivorAnimationBuilder.TacticalKeys`)으로 만들고 매번 손 자세를 굽는다. 시점·시간 배율·소품은 클립을 새로 만들었거나 비었을 때만(인스펙터·편집기에서 고친 값 유지). 다시 만들기 `invoke L4D.EditorTools.SurvivorAnimationBuilder.RegenerateTactical 무기|all`(원본 `AssetBackups/ArmClips/`), 소품만 기본값으로 = `Reset Reload Props`(전술 소품을 비우고 다시 굽는다). 진단 `…GunInfo 무기`(손잡이·탄창 바운즈·간격, 총 로컬)
  - 확인: 네 무기 진행도별 근접 촬영(두 탄창을 쥔 구간·끼움·주머니), 실시간 소총 3.75초(탄창 뺌 0 → 끼움 1.99 → 손잡이 놓음 3.31초)·12/90 → 30/72(남은 탄 보존), 벨트 없으면 `tac=False` 기본 재장전(12/72 → 30/42), 빌드 클라이언트의 권총 전술 재장전을 에디터 호스트가 원격으로 `tac=True`·끼움 소리 1.30초로 재현, 애니메이션 편집기 미리보기에 두 탄창
- **탄창 안 탄 표시** (2026-10-07, `MagazineRounds`): GSR 탄창 메시 `GMAG20rnAni` 의 다중 프레임 블렌드 셰이프 `GMAG20rn_r19`(20 프레임, 무게 5 = 한 칸 빠짐 … 100 = 빈 탄창·급탄판이 위로) — 남은 탄이 **30발 이하**면 30→0발을 20칸에 나눠(무게는 프레임 값으로만) 보여 준다 — 장탄수가 30 보다 작으면 장탄수가 가득의 기준(17발 = 가득, 0발 = 빈 탄창, `MagazineRounds.Set(rounds, capacity)`). 끼운 탄창 = 지금 탄 수(새 탄창을 끼운 뒤엔 가득), 장전 소품 탄창 = 뺀 탄창은 남은 탄 / 새 탄창은 가득(소품도 블렌드 셰이프째 옮긴 뼈 없는 스킨드 메시, `ReloadPropFactory.BakeMagWithShapes`). 다른 셰이프 `GMAG20rn` 은 급탄판만 숨기는 것이라 안 씀. 각 피어 로컬(원격은 복제된 탄 수), 인간형 적은 서버만 실제 탄 수. 확인: `ModelSnapshot.CaptureBlend` 로 무게 0·25·50·75·100 촬영
- **벡터** (2026-10-11 사용자 요청 "커밋에 없는 모델을 벡터라는 새 무기군으로" — 다른 무기를 바꾸지 않고 **9번째 무기로 추가**): `GameDatabase.vector`(번호 8 — `Weapons`·`IndexOf`·`WeaponAt`, 네트워크 무기 번호), 주무기 슬롯
  - 모델: `CharacterModelFactory.BuildVector`(`invoke L4D.EditorTools.CharacterModelFactory.BuildVectorNow`, 진단 `ProbeVector`) — 원본 `Assets/NanaHASHI_3D/.../Vector45` 프리팹을 회전 없이(이미 +Z 총구), 원점 = 개머리 끝, 총열 높이 y 0.023, 총구 = 소음기 앞끝, 손잡이 GripR (0,−0.035,−0.005) · GripL (0,−0.02,0.235), 탄창 = `Pivot Magazine`. 원본 텍스처가 흰색 투톤 디자인이라 흰 총으로 보인다(의도)
  - 스탯(`WeaponFactory` 프리셋): 피해 19 · 1150 RPM · 25/75 · 재장전 2.1초 · aimSmooth 0.075 · 반동 0.55/0.45 · 사거리 70 / 감쇠 18m · **`WeaponData.noiseRadius` 14m**(새 필드 — 0 이면 기본 총성 35m, `WeaponHandler.GunshotRadius`) → 좀비·인간형 적이 듣는 거리가 짧다
  - 소리: `SfxRecipes.SuppressedShot`(퍽 + 기계음, 크랙·에코 약하게) → `Weapons/Vector_Fire_1~4.wav`, 음량 0.55 · 최대 거리 45m, 재장전 = SMG 폴리. 팔 클립 `Arms_Vector_Hold/Reload/ReloadTac`(빌더 생성), 장전 소품 = 모델의 탄창 메시
  - 배치: 테스트 야드 무기 테이블(5자루, 테이블 4.4m) · 챕터 4 스포츠 매장 테이블 · 오픈 미션 주유소 테이블 · 배틀로얄 전리품(가중치 9) · 데스매치 시작 주무기 후보
  - 확인: 1150 RPM 오디오 로그(Vector_Fire 간격), 쥔 자세·재장전 촬영, `Give vector`
- **탄피 배출** (2026-10-11 사용자 요청 "총을 발사하면 탄피를 떨어뜨리게", `Casings` + `CasingSystem` + `Editor/CasingFactory.cs`, 각 피어 로컬): 쏠 때마다 배출구에서 탄피가 옆·위·뒤로 튀어(종류별 2~3.7 m/s + 총 모델 속도 이어받음) 월드 콜라이더에 튕기고 구르다 멈춘다 → 약 7초 뒤 작아지며 사라짐
  - 경로: `WeaponModel.Eject(d, cycled)` 를 사격 연출(`PlayFlash`)과 같은 곳에서 — 소유자 사격·원격 `ShotRpc`·인간형 적 `ShotFx` → 모든 피어가 같은 순간 (위치·튕김은 각자 무작위, 복제 없음). 펌프 샷건은 펌프를 당길 때(0.4초 뒤, 다음 탄을 장전할 때만 `ejectOnCycle`)
  - 표현: 종류마다 메시 파티클 시스템 하나(`[Casings]` 아래, 첫 사용 시 생성) — 메시 = 길이 1·가운데 원점으로 맞춘 사본(파티클 크기 = 실제 길이 → 충돌 구 반지름 = 지름/길이 비율이라 바닥에 눕는다), 회전 = 속도에 비례(Rotation by Speed — 멈추면 회전도 멈춤), 충돌 = World·High·튕김 0.22~0.42·감쇠 0.35~0.6, 최대 200개/종류(40% 넘게 쌓이면 새 탄피 수명을 2초까지 줄임), URP Particles/Lit + GPU 인스턴싱, 그림자 끔
  - 종류(`CasingType`, `GameDatabase.casingMeshes/Materials/Sizes`): 권총 9mm(ENH G19X `9mm_casing.fbx` — 권총·SMG·벡터 ×1.2) / 소총 6.5mm(GSR `6-5casing.fbx` — 돌격소총·헌팅 ×1.15) / 산탄(코드 원통: 빨간 몸통 + 황동 바닥, 2픽셀 텍스처 — 장전 소품과 같은 색). 황동 머티리얼 = 금속 0.85·매끈함 0.72
  - 배출구(`WeaponData.casing/ejectPos/ejectEuler/ejectDelay/ejectOnCycle/casingScale` — `CasingFactory` 가 매 무기 빌드마다 총 모델 정점에서 계산, 규칙이라 덮어씀): 그 길이 자리(z) 단면의 오른쪽 끝 + 4mm, +x 를 위로 기울임(권총 40° 슬라이드 위 · 벡터 20° · 소총 15° · 샷건 25° · 헌팅 20°) / TKB-19(위 탄창 불펍) = 아래로(단면 아래 끝, 로컬 +x → 아래). 이미 만든 에셋엔 `invoke L4D.EditorTools.CasingFactory.BuildNow`(배출구 목록 출력)
  - 소리: 튕길 때(충돌 속도 0.8 m/s 넘게, `OnParticleCollision`) 합성 `Casing_Brass`(작은 관의 비조화 고음 모드 3.1/5.5/7.9/10.2kHz, 5변형) / `Casing_Shell`(둔한 톡, 3변형) — 음량은 충돌 속도 비례, 최대 거리 14m, 동시 5/3개·쿨다운 25/40ms(연사해도 쌓이지 않게)
  - 확인(2026-10-11): 테스트 야드 느린 시간 촬영 — 소총·권총(슬라이드 위)·SMG(아래로)·샷건(펌프 때 빨간 산탄)·벡터·헌팅 배출과 바닥에 흩어진 탄피, 소리 순서(소총 첫 발 0.8초 뒤부터 튕김 / 샷건 발사 → 펌프 +0.32 → 배출 +0.4 → 튕김 약 1초 뒤), 인간형 적 SMG 사격에서도 배출, 개발 빌드에서 황동 탄피 렌더링(셰이더 변형 포함). `DevTools.Casings` = 종류별 살아 있는 수
- 밀치기: 2m·70° 원뿔, 쿨다운 0.6초, 4연속부터 피로 1.2초.
- **근접무기** (2026-10-04, L4D2 방식): `WeaponData.melee` + `meleeRange/meleeArc/meleeHitDelay/meleeMaxTargets`, 보조 슬롯(권총과 맞바꿈, 바뀐 무기는 바닥에 떨어져 다시 주울 수 있음), 탄약 없음(`magazineSize 0`·무한), `roundsPerMinute` = 휘두르는 주기, 누르고 있으면 연속. 휘두르면 `meleeHitDelay` 뒤 **소유자가 판정**: 가슴 높이에서 조준 방향 부채꼴(수평 각도·위아래 70° 이내, 벽 너머 제외) 안의 적을 가까운 순으로 최대 N명, 머리 콜라이더면 ×1.25, `DamageType.Melee`, 경직 1 → 커먼(50HP)은 모두 한 방. 아군·중립(경보차) 제외. 아무도 없으면 앞의 벽을 친다. `MeleeRpc(NotMe)` 로 원격은 모션(판정 시점에 맞춰 `_swingStart` 역산)·소리·타격 재현, 서버는 피해 적용(무기 피해×1.5 상한, 거리 range+2.5m 검사). 소음 6m(총성 35m 대신)
  - 모션: 조준 피벗 아래 모델의 로컬 자세(`MeleePose`): 평소 어깨에 세워 듦 → 바깥 위에서 반대쪽 아래로 쓸어 넘김, 좌우 번갈아. 휴머노이드 손은 모델의 GripR/GripL(없으면 한 손 무기 = 왼손은 가슴 앞)을 IK 로 쥔다
  - **권총 벨트가 있을 때만** 다운(또는 스모커에게 끌려가는 중)되면 근접무기 대신 권총을 쥐고(`UpdateDownedSidearm`, 슬롯을 바꿔 LoadoutNet 으로 복제), 풀리면 근접무기와 원래 들던 슬롯으로 되돌린다(아래 "인벤토리"). 캠페인 이월은 `WeaponHandler.CarriedSecondary`(근접무기면 다음 챕터로)
  - 모델(`WeaponFactory`, +Z = 무기 끝, 원점 = 자루 끝): 프리미티브 도끼/방망이/마체테. 소리: 휘두르기 3종(`Melee_Swing*`) + 타격 `SoundBank.meleeFlesh/meleeWall`
  - 배치: 테스트 야드 근접무기 테이블(무기 테이블 왼쪽), 캠페인 각 챕터 시작 세이프룸 무기 테이블에 하나씩(1 도끼, 2 방망이, 3 마체테, 4 방망이, 5 도끼). 봇은 근접무기를 줍지 않고, 넘겨받으면 주무기로 바꾸거나 붙었을 때만 휘두른다
- **손전등** (2026-10-03, `Flashlight`): 조준 피벗 앞의 스포트라이트(30m, 52°, 따뜻한 흰색에 슬롯 색 18% 섞음)라 드래그된 총구 방향을 비춘다. 팀원 구별용으로 다른 사람 화면에는 슬롯 색 렌즈(발광)와 가산 블렌드 빛줄기 원뿔(9m, 정점 알파로 끝이 흐려짐)이 보이고, 내 화면에선 내 빛줄기를 숨긴다. 카메라가 남의 빛줄기 원뿔 안이나 축 근처(반지름+3.5m)에 들어오면 그 빛줄기를 흐려 화면이 뿌옇게 덮이지 않게 한다. 그림자는 내 손전등만(비용). 켜짐 = 소유자 쓰기 NV, 봇(서버)은 `Survivor.Leader` 의 상태를 따른다. 켜고 끌 때 딸깍(`flashlightClick`), 사망하면 꺼짐. 원뿔 메시는 런타임 생성, 빛줄기 머티리얼 `Flashlight_Beam`(URP Particles/Unlit 가산)·렌즈 `Flashlight_Lens` 는 `SurvivorFactory` 가 만든다

### 생존자 체력 (`SurvivorHealth`, L4D 규칙)
- 영구 HP 100 + 임시 HP(초당 0.27 감소). 피해는 임시 HP부터 깎인다. 아군 사격은 10%.
- HP 0 → **다운**(PVP 배틀로얄은 다운 없이 바로 사망): 다운 체력 300, 초당 3 출혈, 이동 불가. **권총은 권총 벨트가 있을 때만**(2026-10-07 — 이전엔 기본, 없으면 총을 집어넣고 못 쏜다). 팀원이 E 5초 홀드로 소생 → 1 + 임시 29.
- 피해 순서: 방탄복 방어막 → 임시 HP → 영구 HP (아래 "인벤토리")
  - **끌면서 소생**(2026-10-02, `ReviveTarget`): 홀드하는 동안 소생자는 총을 집어넣고 웅크린 채(앉기 속도, 스프린트/점프 불가) 움직일 수 있고, 다운된 팀원은 1m 끈처럼 끌려온다(소생자 속도 피드포워드 + 거리 보정 → `ForcedVelocity`, 벽은 CharacterController가 막음). 소생 진행은 끄는 동안에도 계속되고 E를 떼면 그 자리에 놓는다(진행 초기화). 소생자는 팀원을 바라보고 양손으로 어깨를 잡는다(`ArmRig`), 끌려가는 쪽은 끄는 사람 반대쪽을 본다(`SurvivorHealth.DraggedBy` 동안 스스로 회전 안 함). 한 번에 한 명만 붙잡고, 제압된 팀원은 소생 불가. 홀드가 취소 없이 0.25초 끊기면 자동으로 놓는다(봇이 다른 일로 넘어간 경우). 봇은 제자리에서 소생한다.
- 두 번 다운된 뒤(`maxIncaps=2`)에는 **흑백 상태**, 다음 다운은 사망. 구급상자(5초)는 잃은 체력의 80%를 회복하고 흑백을 해제한다. 진통제는 임시 +50.
- 합계 HP < 40이면 절뚝임(×0.7), 피격 직후 0.35초 둔화(×0.8).
- 제압(`PinnedBy`)과 담즙(`BiledUntil`) 상태도 여기서 관리한다. 전원이 다운 또는 사망하면 `GameFlow`가 전멸 처리 후 6초 뒤 재시작.
- 사망/다운/제압 중엔 `Interactor.CanAct`가 false → 소생·줍기·문·버튼 모두 불가 (포커스/진행 중인 홀드도 해제). 이전엔 사망 후 관전 중에도 시체 위치에서 팀원 소생이 가능했다.

### 인벤토리 (2026-10-07, 사용자 요청 "방탄복·가방·벨트 3종 슬롯")
- **데이터**: `GearData`(SO 하나, `slot` = Armor/Backpack/Belt) — `Generated/Data/Gear/*.asset`, `GameDatabase.gear`(네트워크 번호 = 배열 순서), `GearFactory`(처음 만들 때만 값, `Reset Gear Stats`)
  | 장비 | 효과 |
  |---|---|
  | 탄띠 조끼 `Armor_AmmoRig` | 방어막 15 · 여분 탄창 +4 |
  | 경량 방탄조끼 `Armor_Light` | 방어막 35 · 여분 탄창 +2 |
  | 플레이트 캐리어 `Armor_Plate` | 방어막 60 · 여분 탄창 +1 |
  | 중장갑 방탄복 `Armor_Heavy` | 방어막 90 · 여분 탄창 0 |
  | 소형/전술/대형 등산 배낭 `Backpack_*` | 효과 없음 (플레이스홀더, 추후 기능) |
  | 권총 벨트 `Belt_Sidearm` | 다운·스모커에게 끌려가는 동안 권총 사용 (`BeltAbility.DownedPistol`) |
  | 탄입대 벨트 `Belt_Ammo` | 재장전 때 남은 탄 보존 (`BeltAbility.AmmoRetention`) |
- **방탄복**: 방어막이 임시 HP·영구 HP 보다 먼저 피해를 받는다(아군 사격 포함, 다운 중엔 없음). **자동으로 다시 차지 않는다**(2026-10-08 사용자 요청으로 충전 제거 — 처음엔 8초 뒤 초당 4 회복). 새 방탄복은 가득, **내려놓은 방탄복은 남은 방어막을 줍기 자리가 기억**(`GearPickup._shield`, 다 쓴 방탄복을 벗었다 다시 입어 채우는 허점 방지). 방어막이 깨지는 순간 금속 소리. 여분 탄창 = 주무기 장탄수 × n 만큼 예비탄 최대치 증가
- **벨트**: 권총 벨트 = 다운·스모커 혀에 끌려가는 중(`SurvivorHealth.IsBeingPulled` = `Smoker.IsPulling`, 목조르기 단계·헌터 제압은 아님)에 권총을 꺼내 쏜다(`WeaponHandler.StunnedSidearm/SidearmAllowed/Disarmed` — 없으면 `Holstered`). 봇도 같은 규칙(끌려가며 쏘기 포함). 탄입대 벨트 = 위 "재장전 탄약 규칙"
- **네트워크**: `SurvivorInventory`(생존자 프리팹, 서버 권한) — 장비 번호 NV(`GearNet`) + 남은 방어막 NV(float, 서버 쓰기). `SurvivorHealth.TakeDamage` 가 `Absorb` 를 먼저 부른다. 장비가 바뀌면 `Changed` 이벤트(서버는 바로, 클라이언트는 복제 변화) → 소유자가 예비탄을 새 최대치로 자름
- **줍기** `GearPickup`(in-scene): E = 착용, 같은 슬롯에 끼던 장비가 있으면 **맞바꿔 그 자리에 내려놓고** 없으면 비어서 사라진다. 놓인 장비 번호를 서버 쓰기 NV(−1 = 빔)로 복제해 모든 피어가 모형(장비 종류·색으로 만든 프리미티브 조끼·가방·벨트)을 다시 만들고 트리거를 끈다 — **디스폰하지 않아** ItemPickup 의 "클라이언트에서 안 사라짐" 버그가 없다. 하이라이트도 모형이 바뀌면 다시 모은다(`InteractHighlight.Invalidate`)
- **HUD**: 탄약 위 3줄(방탄복 이름·방어막 현재/최대·탄창 +n / 가방 / 벨트 효과), 팀 패널 체력 막대 위 파란 방어막 막대(체력과 같은 눈금, 100 = 꽉 참)
- **이월**: 챕터 클리어 시 살아 있는 생존자의 장비·방어막을 다음 챕터로(`Campaign`, 장비를 먼저 적용해 예비탄 최대치가 맞게), 사망하면 잃는다
- **배치**: 테스트 야드 = 아이템 테이블 오른쪽 장비 테이블 2개(방탄복 4 / 가방 3 + 벨트 2) · 챕터 시작 세이프룸 뒷벽 앞 테이블(1 경량 조끼·권총 벨트 2 / 2 탄띠 조끼·탄입대 벨트·소형 배낭 / 3 플레이트·권총 벨트 / 4 탄띠 조끼·탄입대 벨트·전술 배낭 / 5 중장갑·권총 벨트·대형 배낭) · 오픈 미션 출발 지점(경량 조끼·탄띠 조끼·권총 벨트 2·소형 배낭) + 통신 기지 마당(중장갑·플레이트·탄입대 벨트·전술 배낭 — 약탈자가 지킴). 봇은 장비를 줍지 않는다
- 확인(2026-10-07): 실제 E 로 줍기/맞바꾸기, 방어막 흡수(60→20→0 + 넘친 20 만 체력)·충전 없음(12초 뒤에도 20)·손상된 방탄복을 내려놓았다 다시 입으면 20 그대로(줍기 프롬프트에 "방어막 20/60"), 벨트 없이 다운 = 사격 불가 / 권총 벨트 다운 = 권총 사격 → 소생 후 원래 무기, 스모커에게 끌려가며 권총으로 스모커 피해, 탄입대 벨트 재장전, 에디터 호스트 + 빌드 클라이언트로 클라이언트 줍기·호스트 맞바꾸기가 양쪽 화면에서 같음

### 커먼 좀비 (`CommonInfected`)
- HP 65(2026-10-05, 50→65), 머리 ×4. 배회 → (경계도·움직임 소리·피격·소음) → 추적 5.8 m/s(개체별 ×0.92~1.12) → 공격 3뎀(예비동작 0.3초, 쿨 1.1초). 3.5m 밖에서는 좌우로 흔들며(지그재그 `weaveSpeed`) 달려온다.
- 밀치기와 샷건으로 경직 0.9초, 사망 시 물리 쓰러짐, 고데미지 헤드샷이면 머리가 날아간다. 시체 최대 40구, 12초 후 제거. 담즙 맞은 생존자를 우선 추적.
- **부위 타격/파괴** (2026-10-05): 판정 콜라이더는 전부 움직이는 부위에 있다(몸통 캡슐 ×1, 머리 구 ×4, 위팔·아래팔·허벅지·정강이 박스 = `Hitbox.part`, 본체 피해 ×0.4 `LimbDamageScale`). 루트엔 콜라이더가 없고 키네마틱 리지드바디가 자식들을 묶는다(사망 시 그대로 물리 몸). 맞은 부위는 `DamageInfo.part`/`ShotImpact.part` 로 서버까지 간다
  - 서버가 부위별 **원래 피해**(총알은 ×0.4 를 되돌림, 근접은 그대로)를 쌓아 팔 40 / 다리 50 을 넘으면 절단: 권총·소총 2발, SMG 2~3발, 헌팅 1발, 샷건 펠릿 2~3개. 팔다리 사격은 잘 안 죽는 대신(권총으로 다리 둘 = 4발에 57.6 피해 < 65) 무력화한다. 근접무기는 어느 부위든 한 방(맞은 팔다리도 떨어짐)
  - 다리 하나 = 깽깽이 절뚝(속도 ×0.5) / 다리 둘 = 기어오기(1.3 m/s, 사거리 1.0, 피해 ×0.67, 발목 할퀴기·물기) / 팔 하나 = 예비동작 ×1.35·쿨다운 ×1.7(남은 팔로 공격, 더 크게 휘두름) / 팔 둘 = 박치기(예비동작 0.5초 고개 젖힘, 사거리 1.05, 쿨 ×1.4). 다리가 떨어지면 휘청(경직 0.7), 팔은 0.4초 움찔. 공격 길이는 시작할 때의 부위 상태로 고정, 복제는 상태 NV 의 시작/끝 시각
  - 연출(`InfectedVisual.Sever`): 팔다리 렌더러/콜라이더 끄기 + 피 묻은 단면(`stumps`) + 메시를 복사한 물리 조각(Debris 레이어, 9초, 최대 48) + 피 + `gib` 소리
- **애니메이션** (`InfectedAnimations` → `InfectedVisual`): 관절 리그(엉덩이→몸통→목/어깨→팔꿈치, 엉덩이→무릎)용 클립 14개를 에디터가 위상 함수로 정의해 굽는다 — 제자리·배회·질주·질주(팔 치켜든 변형)·절뚝 L/R·기어오기·공격 L/R·박치기·기어 할퀴기 L/R·기어 물기·경직. 엉덩이 높이는 디딘 발(발끝/뒤꿈치 포함)이 바닥에 닿게 자동 계산
  - 런타임은 `PlayableGraph`(수동 평가) 믹서: 보행 클립은 실제 속도/보폭으로 위상을 진행(미끄러짐 없음), 동작 클립은 복제된 진행도(`AttackPhase`/`StaggerAmount`)로 같은 시점. 그 위에 **보정**: 개체별 박자(×0.9~1.18)·두 질주 클립 비율·팔 휘두름 세기(×0.75~1.45), 펄린 노이즈 팔 휘두름(달릴수록 크고 몸 바깥으로 → 팔을 맞히기 쉽게), 머리/몸통 휘청, 선회 시 안쪽·가속 시 앞으로 기울기, 부위별 피격 반동 스프링(맞은 팔다리가 튕김)
  - 좀비 한 마리 콜라이더 ~10개 → 겹침 버퍼 확대(근접/밀치기 128, 카메라 가림 96, 바디블록 64 + 리지드바디 단위 중복 제거), 밀치기 각도는 대상 루트 기준, 봇은 `CommonInfected.AimPoint`(실제 머리/몸통 위치, 기어오는 좀비도 맞힘)
  - 확인: `invoke L4D.EditorTools.InfectedPosePreview.Sheet A:/.../poses.png`(에디트 모드) → `poses_side.png`/`poses_front.png` 에 클립별 주요 시점 콘택트 시트

### 특수 감염자 (`SpecialInfected` 베이스: 제압/경직/사망, `PoseCrouch/ArmsForward/ArmsUp` → `SpecialVisual`)
| 종류 | HP | 요점 |
|---|---|---|
| Hunter | 250 | ≤14m에서 0.55초 웅크림 → 포물선 도약 → 깔아뭉개기 4뎀/0.4초. 공중에서 밀치면 튕겨냄(스킷). |
| Boomer | 50 | 5.5m 부채꼴 구토 → 담즙 10초 + `AIDirector.BileMob`. 사망 시 3.5m 폭발 담즙, 구토 후 후퇴. |
| Smoker | 250 | 26m 혀(예비동작 0.8초) → 3.2 m/s로 끌어당김 → 목조르기 3뎀/0.5초. 시야 0.25초 차단, 누적 피해 50, 밀치기로 해제. |
| Tank | 3000 | 크기 1.75. 펀치 24뎀 + 넉백, 12~38m 바위 투척. 밀치기/경직 면역, 등장 중 호드 정지, 보스 바. |
머리 배율은 특수 감염자 ×2, 탱크 ×1.

### 애니메이션 편집기 (2026-10-07, `AnimEditRig` + `AnimEditRigEditor` + `AnimEditorSetup`, 사용자 요청 "씬 기반, 본 하이라이트, 인게임/씬에서 수정 후 저장, 불러오기")
- 대상: **휴머노이드 머슬 클립 .anim** (동작 클립 `Survivor/Actions`, 무기 팔 클립 `Weapons/Arms_*`, 새 클립). FBX 안 클립(Kevin·Quaternius 등)은 **읽기 전용으로 불러와 다른 이름으로 저장**
- 원리: 클립의 머슬 커브 95개 + RootT/RootQ 를 리그에 복사(직렬화 — 도메인 리로드·플레이 진입에도 유지) → 지금 시각에 평가해 `HumanPoseHandler.SetHumanPose`. 본을 돌리면 `GetHumanPose` 로 머슬을 다시 읽어 키 → 다시 평가해서 보여 준다 (**머슬 한계로 잘린 값이 보이는 그대로 저장**, 비틀기 등 한계 밖 회전은 돌아온다). 키는 항상 프레임(30fps) 위, 새/고친 키는 부드러운 접선. **한 자세 클립(≤2프레임)은 고치면 모든 키를 같은 값으로**(두 키가 어긋나 흔들리던 문제 방지)
- **씬에서**(편집 모드·플레이 중 모두): 메뉴 `L4DLike/Animation Editor/Open Editor Scene` → `L4D_AnimEditor`(바닥·1m 격자·+Z 정면 표시·조명·카메라·리그) → 리그(`AnimEditRig`) 선택. Scene 뷰에 본을 점·선으로(왼쪽 파랑 · 오른쪽 빨강 · 가운데 노랑, 선택 = 노란 큰 점 + 이름) → **점 클릭 = 선택, 회전 핸들로 돌리기**(골반 + 이동 도구(W) = 이동 핸들, 로컬/전역 = 툴바 Pivot Rotation), 핸들을 놓으면 자동 키. 단축키 K 키 · , . 프레임 · [ ] 이전/다음 키 · P 부모 본. 아무 씬에 `AnimEditRig` 를 붙여도 된다
  - 인스펙터: 모델(하진/도윤/미아/카터 모델, Kevin 마네킹 남/여) · 클립(오브젝트 필드 / 검색 목록 / 새 클립(현재 자세)) · 타임라인(프레임 눈금·키 = 노란 표시·클릭/드래그로 이동, 재생/정지, 이전/다음 키, 키 설정/삭제, +1프레임, 자동 키) · 자세(복사·붙여넣기·**좌우 반전**·되돌리기/다시 — 자체 되돌리기 스택 80단계, Unity Ctrl+Z 와는 별개) · 선택 본(본 목록, 로컬 회전 값 직접 입력, 이 본만 되돌리기, 부모 본) · 보기(손가락 본, 제자리, 총 미리보기) · 저장/다른 이름으로 저장(파일 대화상자)/원본 다시
- **게임 화면에서**(플레이 중): 같은 리그가 왼쪽에 패널(IMGUI, Freesentation)을 띄우고 본을 화면에 그린다 — 좌클릭 = 본 선택, 선택 후 빈 곳 좌드래그 = 본 회전(Shift = 화면 축으로 굴리기), X/Y/Z 슬라이더(놓으면 확정), 우드래그 = 카메라 회전 · 휠 = 확대 · 가운데 드래그 = 이동, K · , . · Ctrl+Z/Y · Ctrl+S. 편집 씬에서 플레이하면 메인 카메라를, **게임 씬(챕터·테스트 야드 등)에서는 F9**(개발 빌드/에디터, `DevTools.AnimEdit`)로 내 생존자 모델을 3m 앞에 띄워 전용 카메라로 편집 — 그동안 게임 입력 차단(`PauseMenu.BlocksInput`)·게임 HUD 캔버스 숨김·커서 풀림, F9/닫기로 되돌림
- **총 미리보기**: 무기 팔 클립(`Arms_<무기>_*`)이면 게임·굽기와 같은 자리(오른쪽 어깨 관절 + `holdOffset`, 정면 조준, 근접은 `MeleeIdleRot`)에 총 모델을 띄운다 (재장전 클립도 총은 유지 자세 자리)
- **카메라 시점**(게임 화면 패널 / 명령 `cam front|back|right|left|top|yaw,pitch[,거리]`): 앞·뒤·오른쪽·왼쪽·위 — 위에서 보면 총열과 오른쪽 어깨 정렬이 잘 보인다. 편집 씬 저장 `invoke L4D.EditorTools.AnimEditorSetup.SaveNow`
- **저장 훅**: 무기 팔 클립(`Animations/Weapons/`)을 저장하면 손 자세(`WeaponData.arms`)를 자동으로 다시 굽는다(`SurvivorAnimationBuilder.BakeArmsOnly` — 이동 클립 측정은 건너뜀). 플레이 중 저장하면 `SurvivorAnimSet.Refresh()` 로 생존자 클립 그래프를 다시 만들어 바로 반영. 같은 세션에 처음 덮어쓰는 파일은 원본을 `AssetBackups/AnimEditor/<이름>_<시각>.anim` 에 복사(로컬, gitignore)
- 저장/불러오기는 에디터에서만(빌드에선 편집만). 일반(비휴머노이드) 클립·블렌드 셰이프는 대상 아님. 키를 안 찍은 변경(자동 키 끔)은 프레임을 옮기면 사라지고, 저장하면 지금 프레임에 찍힌다
- **한 키의 일부 근육을 클립 전체로**(2026-10-10, 사용자 요청 "첫 키에서 고친 오른손을 다른 모든 키에"): 파일 기준 `invoke L4D.EditorTools.AnimEditorSetup.CopyKeyToAll "클립경로|근육 앞부분;…[|키 번호]"`(값만 바꾸고 기울기 0, 원본 백업, 무기 팔 클립이면 손 자세 다시 굽기) / 리그 안에서 `spread 앞부분;…[,키]`(되돌리기 가능). 앞부분은 커브 이름 규칙(`Right Arm`, `Right Hand`, `RightHand.` …). `diff` = 리그와 저장된 파일이 다른 커브(키 시각:파일→리그) — 파일을 고치기 전에 리그에 저장 안 한 편집이 있는지 확인하고, 고친 뒤엔 리그에 다시 `load`(안 그러면 편집기에서 저장할 때 옛 값으로 덮어씀). 적용 예: `Arms_Pistol_ReloadTac` 오른팔·오른손 9커브 = 첫 키 값(전술 재장전 오른손이 처음부터 끝까지 같은 그립)
- 확인/자동화: 편집 모드 `invoke L4D.EditorTools.AnimEditorSetup.Do "명령"`, 플레이 중 `invoke L4D.DevTools.AnimEditDo 명령` (`AnimEditRig.Command`: `load 경로[|클립]` · `time 초` · `rotate 본,x,y,z`(로컬 오일러 더하기 + 자동 키) · `select 본` · `key` · `delete` · `mirror` · `undo`/`redo` · `copy`/`paste` · `save [경로]` · `revert` · `new 이름` · `fingers 0|1` · `play 0|1` · `info`), 게임 씬 `invoke L4D.DevTools.AnimEdit open|close`, 편집 씬 열기 `invoke L4D.EditorTools.AnimEditorSetup.OpenNow [rebuild]`
- 검증(2026-10-07): 편집 모드에서 불러오기 → 본 회전 → 저장 → 다시 불러오기로 같은 자세, 한 자세 클립 두 키 일치, 16키 클립 중간 키 추가, FBX 읽기 전용 저장 거부/다른 이름 저장, 팔 클립 총 미리보기·저장 훅 재굽기, 덮어쓰기 백업. 편집 씬 플레이 = 패널·본 그림(손가락 포함)·키 표시 촬영, 테스트 야드 F9 = 내 모델·HUD 숨김·편집·저장·닫고 HUD 복귀 촬영. ⚠ 검증 중 테스트 순서 실수로 `Parkour_Vault.anim` 을 덮어썼다가 git 에서 되돌림(그래서 백업 기능 추가)

### 인간형 적 (2026-10-07, `Scripts/Humans/`, 사용자 요청 "처음부터 적대인 애들과 중립인 애들로 나눠서")
- **진영**(`HumanFaction`, `Team.Human` — 경보차 같은 `Team.Neutral` 과 달리 총알이 맞고 관통한다):
  - **적대(약탈자)** = 생존자를 보면 쏜다, HP 125. 생존자를 발견하거나 맞으면 같은 무리(25m)를 부르고, 30m 안 총성은 확인하러 간다(Search)
  - **중립(떠돌이 생존자)** = 감염자만 쏜다, HP 100. 생존자에게 맞으면 첫 번째는 경고(쏜 사람에게 토스트 "쏘지 마!", 같은 연사 1.2초 안은 한 번으로 — 그 안에 누적 40 이상이면 바로), 경고 뒤 20초 안에 다시 맞으면 **같은 무리(`groupId`) 전체가 적대**로(전체 토스트). 밀치기도 맞은 것으로 친다
  - 둘 다 감염자와 싸우고, 약탈자 ↔ 중립은 서로 무시. 같은 편은 쏴도 맞지 않는다(레이가 지나감)
- **AI**(`HumanNPC`, 서버, NavMeshAgent — 회전은 AI 가): Idle(거점 6m 서성임) → Alert(소리/의심 쪽을 봄) → Combat → Search(마지막 위치, 10초) → Idle
  - 지각 0.2초마다: 감염자 = 추적 중이면 22m, 평온하면 8m(가림 없음) / 특수 감염자 바로. 생존자(적대일 때만) = 시야 120°·38m(앉으면 ×0.6, 5m 안은 각도 무관)·가림 없음 → 경계도가 거리에 따라 5~0.8/초로 차고 1 이면 교전(교전 중엔 각도 무관). 좀비가 6m 안이고 생존자가 확실히 멀면 좀비 먼저
  - 교전: 무기별 선호 거리(산탄 7 / 권총 11 / SMG 13 / 소총 18 / 헌팅 26m) — 안 보이면 마지막 위치로, 멀면 다가가고, 좀비가 3.5m 안이면 물러나며, 아니면 1.6~3.4초마다 옆으로 조금씩. 몸은 목표 쪽(8방향 걸음 클립이 옆걸음/뒷걸음)
  - 사격: 조준(월드 yaw/pitch)을 SmoothDamp 0.16초로 따라가 오차 8° 안이면 발사. 자동 = 3~5발 점사(간격 ≥0.11초) + 0.6~1.3초 쉼, 반자동 0.4~0.8초. 오차 원뿔 = 3° + 0.9°/10m + 목표 속도×0.35 + 내 속도×0.4 (산탄은 ×0.6, 최소 무기 hip 퍼짐). 실제 레이캐스트(엄폐가 통함), 탄창·재장전(무기 재장전 시간, 샷건은 4발). 생존자 피해 = 무기 피해 × 0.25(산탄 × 0.6 더), 감염자/다른 진영 = 무기 피해 × 부위 배율. 측정: 18m 에 가만히 선 생존자에게 SMG 약탈자 10초 45 피해
  - 총성은 `Noise.Emit(.., human)` → 평온한 좀비가 그 사람에게 몰려가고(`CommonInfected.AlertTo`), 다른 인간형 적은 듣는다(`Hear`)
  - 사망: 무기를 떨군다(`WeaponPickup.SpawnDropped` — 주울 수 있음), 25초 뒤 시체 제거
- **커먼 좀비**: 생존자보다 확실히(거리² 0.7배) 가까운 인간형 적(18m 안)이 있으면 그쪽을 쫓아 때린다(피해 ×2 = 6), 평온할 때 7m 안에 보이면 알아챈다, 인간형 적에게 맞으면 그쪽으로. 특수 감염자는 인간형 적을 노리지 않는다
- **봇**: 적대 인간형 적을 일반 좀비보다 먼저 쏘고(사거리 ×1.4), 중립은 쏘지 않으며 사선(목표까지 반경 0.6m)에 중립이 있으면 사격을 멈춘다
- **표현**(`HumanNpcModel`, 각 피어): Kevin 마네킹(`HumanM/F_Model.fbx`) + 생존자와 같은 `SurvivorAnimator`(8방향 이동 + 무기 팔 클립 + 사망 = `Dead` 동작 클립). 상체를 조준 쪽으로 비틀고(좌우 70%·위아래 45%), 총을 오른쪽 어깨 조준 피벗에(재장전 중엔 굴림), 손은 무기 팔 클립의 구운 손 자세로 IK — `SurvivorModel` 과 같은 규칙. 평소엔 총구를 12° 내림. 발소리 = 걸음 위상, 목소리 = 생존자 합성 목소리(여 = High)
  - 생김새(`HumanFactory`): 적대 = 어두운 몸 + 빨간 마스크 띠·검은 비니·조끼(빨간 줄)·벨트 / 중립 = 카키 몸 + 파란 모자·국방색 조끼·배낭. 판정 콜라이더는 뼈마다(머리 구 ×2.5, 가슴·골반 상자 ×1, 팔 ×0.6·다리 ×0.7 캡슐, 부위 = `BodyPart`)
- **복제**: 위치/회전 = NetworkTransform(서버), 상태 NV 하나(행동·적대·무기·재장전 시작/끝·사망 시각) + 조준 NV(0.1초마다 1.5° 넘게 바뀌면) + `ShotRpc`(끝점·종류 → 섬광·총성·트레이서·착탄을 각 피어의 총구 기준으로). 탄 수·목표·경계도는 서버만. 에디터 호스트 + 빌드 클라이언트로 클라이언트 화면의 이동/사격 연출·클라이언트 사격 피해·사망·떨군 무기 확인
- **배치**: `HumanCamp`(씬, 서버: 시작 1.2초 뒤 또는 `triggerDistance` 안에 오면 반경 안에 count 명, 무기는 목록을 돌려가며, 캠프 = 한 무리). 오픈 미션 = 통신 기지에 약탈자 4(소총·SMG·산탄·헌팅, 좀비 둥지 대신) + 주유소에 중립 3(SMG·권총·산탄, 둥지 대신) + 각각 힌트 영역 + 돌아다니는 약탈자·중립 정찰대 하나씩(아래 오픈 미션 "정찰대"). 캠페인 챕터엔 아직 없음

### PVP 배틀로얄 (2026-10-10, 사용자 요청 "PVP 모드 — 배틀로얄로, 오픈필드로", `Scripts/Pvp/` + `Editor/Campaign/CampaignBuilder.BattleRoyale.cs`)
- **씬** `L4D_BattleRoyale`(게임 번호 7, 빌드 순서 8, 메뉴 `L4DLike/Build Battle Royale (PVP)`): 오픈 미션 "외곽 농촌 지대"의 지형·거점을 그대로 짓고(같은 빌더 함수·같은 시드, 지형 데이터만 `L4D_BattleRoyale_TerrainData` 로 따로) 미션 요소(목표·헬기·신호 상자·탑승 구역·둥지·인간형 캠프·힌트·출발 구역)를 걷어낸 뒤(`StripMission`) 전리품·시작 지점·자기장 컨트롤러·미니맵을 넣는다. 정찰대 없음, 디렉터는 켜지 않는다(호드·특수 없음) — 배회 구역에 미리 깐 좀비 44마리만(`prePopulation`)
- **큰 맵** (2026-10-11 사용자 요청 "현재의 3배 정도 크기, 더 많은 구조물과 건축물" — **넓이 3배**로 해석: 플레이 영역 ±140 → ±245m(490m, 넓이 3.06배), 지형 540m · 높이맵 513 · 칠 1024, `CampaignBuilder.SetFieldSize(270, 245, 513, 1024, outer: true)` — 오픈 미션은 그대로 160/140/257/512): 가운데 = 오픈 미션 지도 그대로, **바깥 고리**(`CampaignBuilder.BattleRoyaleOuter.cs`, `_brOuter` 일 때만)에 거점 8곳 — 공업 단지(NE 178,168: 공장·창고·굴뚝·탱크) · 휴게소 식당(N 30,212) · 군 기지(NW −180,172: 막사·감시탑·헬기장·모래주머니) · 목장(W −212,−30: 헛간·축사·울타리) · 철도 야적장(SW −182,−170: 철로·화차·역사) · 변전소(S −30,−212: 철탑·변압기·관리동) · 교외 주택가(SE 182,−172: 집 6채) · 채석장(E 214,30: −5m 구덩이·크레인·장비). 바깥 순환 도로 + 가운데 간선 연장 + 철로 띠, 바깥 숲·언덕(`OuterForests/OuterBumps`), 바위·나무 수는 넓이 비례. 흐름 검증점에 바깥 거점 추가 → `[L4D] BattleRoyale route: OK (15 points, 2178m)`, 네트워크 오브젝트 ~250개 해시. 스폰 구역 = 오픈 미션 표 + 바깥 거점 구역(번호 100+, `BattleRoyaleOuterZones`)
- **규칙**(`GameRules` 정적 스위치 — `BattleRoyale.Awake` 가 모든 피어에서 켜고 `OnDestroy` 가 끈다): 4슬롯 개인전(플레이어 + 빈자리 봇, `Net.MaxPlayers` 그대로)
  - 생존자끼리 피해 100%(`PvpDamageScale`, 협동의 아군 사격 10% 대신), **머리 높이**(캡슐 꼭대기 30cm — 생존자는 머리 판정 콜라이더가 없다)에 맞으면 ×2(`PvpHeadshotScale`, 서버 상한 무기 피해×4 안), **다운 없이 바로 사망**(`SurvivorHealth`), 시작 후 **휴전 10초**(`GameRules.Truce` — 생존자끼리 피해 0, 봇도 생존자를 안 쏨)
  - 사선·관통·히트마커·근접·밀치기 피해가 다른 생존자를 적으로 본다(`GameRules.Hostile(team, target)` — `WeaponHandler` 의 `target.Team == team` 비교를 대신함)
  - 시작: 서버가 시작 지점 후보 20곳(빌더: 28m 격자에서 지형 위·맵 가운데까지 길이 이어지는 곳을 가장 먼 점 고르기) 중 서로 먼 4곳을 무작위로(`BattleRoyale.SpawnPose`, `GameFlow.SpawnTeam` 이 부름), 시작 무기 = 권총만(15/45)
  - 끝: 살아 있는 생존자가 1명 이하가 되면 우승(동시에 모두 죽으면 마지막에 죽은 쪽 1위) → `GameFlow.End` → 10초 뒤 같은 씬 재시작(새 라운드, 네트워크 씬 로드). `GameFlow.failWhenAllDown` 은 끔. 캠페인 이월 상태는 시작 때 지운다
- **자기장**(`BattleRoyale.phases` — 빌더가 넣는다, 서버): 처음 원 = 중심 (0,0) 반지름 = 플레이 영역 × 1.45(큰 맵 355m, 맵 전체) → 휴전이 끝나면 7단계 — 대기(다음 원이 지도에 보임) → 축소. (대기/축소/반지름/초당 피해) = 60/60/210/1 · 45/45/130/2 · 40/40/80/4 · 35/35/45/7 · 25/25/22/12 · 20/20/9/18 · 15/15/4/25 → 약 8분 뒤 마지막 원(4m) 유지(작은 맵 시절 6단계 205m 시작). 다음 원 중심 = 지금 원 안에서 새 원이 들어가는 무작위 자리, 플레이 영역 안, **지형 위이고 시작 지점에서 걸어갈 수 있는 곳**(지붕 위 NavMesh 섬 제외 — 마지막 원이 지붕에 잡히면 아무도 못 들어간다). 원 밖은 1초마다 그 단계 피해(`DamageType.Zone` — **방탄복 방어막 무시**)
  - 복제: `ZoneNet`(단계·from/to 중심·반지름·대기 시작·축소 시작/끝·피해) NV → 각 피어가 `Net.Now` 로 지금 원을 계산(`BattleRoyale.Circle`), `ScoreNet`(슬롯별 처치·순위·우승·휴전 끝) NV, 처치 피드 = `KillRpc`(NotServer, 서버는 바로) — `SurvivorHealth.ServerKilled`(사망 순간의 막타 정보)로 처치자·무기·헤드샷·원인(생존자/자기장/감염자)
  - 벽: 각 피어가 만드는 열린 원통(반지름 1·높이 1 메시를 원 크기로 스케일, y −30~90) + `BR_ZoneWall.mat`(URP Particles/Unlit 반투명 양면, 정점 알파로 위쪽이 흐려짐, 세로 줄무늬 `BR_ZoneStripes.png`)
- **전리품**: 거점에 원래 있던 보급은 1회용으로(무기 테이블 = 1자루씩, 탄약 더미 = 2번 — `AmmoPile.uses` 추가) + 집 안 구석마다 2~3개(빌더가 지은 집 목록 `_houses`, 바깥 거점 집 포함) + 들판 보급 상자 75개(큰 맵, 상자 위 1~2개, 도로·거점·밭 밖, 서로 18m). 표(가중치): SMG 18 · 벡터 9 · 샷건 14 · 소총 14 · 헌팅 7 · 근접 3종 각 3 · 진통제 12 · 구급상자 7 · 탄약 더미(1회) 16 · 방탄복 경량 6/탄띠 5/플레이트 4/중장갑 2 · 탄입대 벨트 4. 빌드 때 같은 시드라 배치는 매번 같다
- **봇 PVP**(`SurvivorBot.UpdatePvp`, 서버): 리더 없이 혼자 — 목표 = 보이는 다른 생존자(45m, 지금 겨누던 대상 우선) > 다가오는 좀비·특수. 생존자 상대는 조준 오차 1.2m 에서 0.6초 평활로 줄고(좀비 0.7m/0.35초), 처음 발견 후 0.35~0.75초 반응, 머리 15%. 이동: 원 밖이거나 다음 원 밖이면 다음 원 안쪽 절반의 지점으로(원 밖이면 스프린트) / 생존자와 교전 중이면 28m 밖은 접근·7m 안은 물러나며 옆걸음·그 사이는 1.2~2.8초마다 방향 바꾸는 옆걸음 / 아니면 다음 원 안의 남은 전리품(90m 안, 거리에 무작위)이나 원 안 무작위 열린 땅을 돌아다닌다. 줍기(30m 안): 주무기 없음·화력(피해×펠릿×연사)이 15% 넘게 센 총·방탄복/벨트가 없으면 장비·탄약·회복템. 회복은 겨누는 적이 없을 때만, 팀원 치료·소생·구출 없음
  - 이때 고친 봇 버그(협동에도 적용): ① 아이템을 줍는 거리 1.6m → 2.1m(길 끝 = 탁자 가장자리에서 3D 거리가 1.6m 를 넘어 영원히 서 있었다) + 3초 동안 가까워지지 않으면 그 물건은 30초 포기 ② 배회 목표를 하늘에서 쏜 레이로 고르면 지붕(천장 위 NavMesh 섬)에 잡혀 길 끝에서 멈췄다 → 지형 위 + 끝까지 이어지는 길(`Reachable`)만, 길이 끝났는데 못 닿으면 다시 고름
- **HUD**(`BattleRoyaleHUD`, HUD 캔버스 아래 — 처치 피드는 데스매치와 공용 `KillFeedView`): 오른쪽 위 **미니맵** 240px(빌더가 위에서 레이를 쏴 CPU 로 구운 `BR_Minimap.png` — 지형 칠 색 + 물체 머티리얼 색 + 언덕 음영, `BattleRoyale.minimap/mapMin/mapSize`) + 지금 원(흰 점 72개) + 다음 원(하늘색 점선) + 내 위치·시선 화살표(죽으면 관전 대상), 그 아래 "생존 N명 · 처치 K" + 처치 피드 5줄(8초, 나 = 금색, 슬롯 색, 무기·헤드샷 / "— 자기장"). 위 가운데 타이머(휴전 / 축소까지 / 축소 중 / 마지막 원 + 단계·피해). 원 밖 = 파란 화면 맥박 + "자기장 밖! 안전 구역 ↗ 85m (−4/초)", 다음 원 밖 = 작은 안내. 팀 패널은 내 줄만(`SurvivorHUD`), 가운데 큰 글씨(`BattleRoyaleHUD.Overlay`): 제목 "배틀로얄" / "탈락 · N위 · 처치 K · 관전 중" / "우승! 최후의 생존자" · "<이름> 우승 · 내 순위" + 새 라운드 초. 이름 = 닉네임(봇은 "도윤(봇)")
- **줍기 동기화 버그 수정**(2026-10-02 보고 "호스트가 가져간 진통제가 클라이언트엔 남음"): in-scene 줍기(`ItemPickup`·씬의 `WeaponPickup`·`AmmoPile`)는 다 떨어져도 디스폰하지 않고 모든 피어가 복제된 남은 수량 0 을 보고 렌더러·콜라이더를 끈다(`Interactable.ShowDepleted` — 서버는 바로, 클라이언트는 NV 변화, 중간 참가자는 스폰 때). 떨군 무기(동적)는 그대로 디스폰
- 확인(2026-10-10): 시작 지점 4곳 분산(W·N·S·SE), 휴전 → 1단계 → 축소 → 원 밖 피해(방어막 무시)·파란 화면·방향 안내·미니맵 두 원 촬영, 벽 안/밖 촬영, 처치 피드(내 처치·자기장)·우승/탈락/순위 화면·관전·재시작, 봇 3명 라운드 여러 번(봇끼리 교전·처치로 우승, 끼임 없음). 에디터 호스트 + 빌드 클라이언트: 클라이언트 HUD(타이머·미니맵·생존 수·내 줄만), 호스트가 주운 구급상자가 클라이언트에서 `shown=False`, 호스트→클라이언트 권총 2발 100→28(양쪽 같음), 클라이언트→호스트 처치(처치 수·순위 반영), 클라이언트 처치 피드(KillRpc)·탈락 3위 화면·관전, 네트워크 재시작으로 새 라운드
- 개발 명령: `BR`(단계·원·휴전·생존·슬롯별 처치/순위/원 안) · `BRSkip`(지금 단계 앞당김: 휴전 끝 → 바로 축소 → 바로 다음 단계, 호스트) · `BRKill 이름[,me]`(처치 — me = 내가 쏜 것으로, 아니면 자기장) · 에디터 `invoke L4D.EditorTools.CampaignBuilder.BakeMinimapNow`(열린 배틀로얄 씬의 미니맵만 다시 굽고 저장) · `…ProbeTerrainAlpha x,z`(지형 칠 레이어 무게)

### PVP 데스매치 — 팀 / 개인 (2026-10-10, 사용자 요청 "팀/개인 데스매치 모드도 추가, 그를 위한 적합한 맵도", `Scripts/Pvp/Deathmatch*.cs` + `Editor/Campaign/CampaignBuilder.Arena.cs`)
- **씬** `L4D_Arena` "화물 야적장"(게임 번호 8 = 팀 / 9 = 개인 — 같은 씬, `Deathmatch.Awake`(서버)가 `GameScenes.Chosen` 으로 방식을 고름(`GameScenes.IsTeamDeathmatch` = 8·10·11), 로비에서는 방식 번호를 고른 뒤 맵 씬을 따로 로드, 빌드 순서 9, 메뉴 `L4DLike/Build Arena (데스매치 맵: 화물 야적장)`): 84×60m 점대칭 컨테이너 야적장 — 서쪽/동쪽 기지(팀 색 바닥, 은은한 발광) · 가운데 4문 창고 + 지붕(경사로 2개, 헌팅 라이플 45초 부활) · 컨테이너 줄·높은 자리(경사로, 소총) · 가운데 엄폐(저지 방벽·드럼통). 줍기는 모두 다시 생긴다(`respawnTime`: 무기·아이템·탄약·장비 — `Interactable.ShowDepleted` 로 숨겼다 다시 보임). 지형 없음 → 미니맵은 레이로 굽고(`BakeMinimap`, `Arena_Minimap.png`), 봇 배회 지점은 빌더가 넣는다(`GameRules.RoamPoints`). 감염자 없음(`prePopulation` 0), `GameFlow.failWhenAllDown` 끔·`restartDelay` 12초. 검증 `ValidateArena` → `[L4D] Arena route: OK`
- **규칙**(`GameRules`): `Pvp` + 팀전이면 `Teams`(같은 팀은 아군 — 피해 `PvpFriendlyFire` 0, 사선·히트마커·봇 목표에서 빠짐, `GameRules.Enemies/Hostile`). 팀 = `GameRules.TeamOf(slot)` = `BravoMask`(bit = 브라보, 기본 0b10101010 = 홀수 슬롯 — 호스트와 첫 참가자가 다른 팀, 로비에서 바꿈, `DmNet.bravo` 로 복제해 매 프레임 맞춤). 정원의 절반씩(로비 8명 = 4 : 4, 메뉴에서 바로 호스트하면 4명 = 2 : 2), 빈자리 봇 — **로비에서 봇 참가를 끄면 사람만**(아래)
  - 시작 5초 카운트다운(휴전) → 팀전 먼저 25킬 / 개인전 먼저 15킬 / 8분 제한(시간이 끝나면 점수가 높은 쪽, 같으면 무승부) → `GameFlow.End` → 12초 뒤 같은 씬 재시작(로비에서 시작했으면 로비로)
  - 죽으면 4초 뒤 부활(`Deathmatch.Respawn`: 순간이동 `SurvivorMotor.Teleport(pos, yaw)` + 체력 초기화 `SurvivorHealth.ResetHealth` + 부활 보호 2.5초 `ProtectedUntil` + 아이템·장비 비우기 + 무기 초기화 `WeaponHandler.ResetLoadout(무작위 주무기: SMG·소총·샷건·벡터)`). 부활 지점 = 우리 기지(+15) · 맵 곳곳 지점, 적이 보면 −40 · 적 12m 안 −30 (기지 앞 캠핑 방지). 시작 지점 = 팀 기지에서 팀 안 순번(로비 팀 배정과 무관하게 겹치지 않음) / 개인전 = 흩어진 지점
  - 복제: `DmNet`(방식·슬롯별 처치/사망(`SlotBytes` — ulong 하나에 슬롯 8개 바이트)·시작/끝 시각·슬롯별 부활 시각 r0~r7·승자·팀 배정·로비 여부·봇) NV 하나, 처치 피드 = `PvpFeed` + KillRpc
  - **봇 참가 끔**(2026-10-11 사용자 요청, `DmNet.bots` ← `PvpMatch.Bots` ← 로비): `GameFlow` 가 사람 슬롯만 스폰(`BotsFill`), 경기 중 들어온 사람은 그 슬롯에 새로 스폰(`OnClientReady` → `SpawnSurvivor` + `Deathmatch.OnLateJoin` 부활 보호), 나간 사람의 생존자는 봇으로 바뀌지 않고 디스폰(토스트도 "봇이 대신합니다" 없이). 순위표·점수판은 남은 생존자만(나간 사람의 처치는 팀 점수에 남음). 시작 지점은 아레나 팀당 6 · 개인전 12 라 8명까지 겹치지 않는다
- **HUD**(`DeathmatchHUD`): 위 가운데 점수 막대(알파 n : 시간 : n 브라보 / 개인전 = 1위·내 점수) · 오른쪽 위 점수판(처치/사망, 나 = 금색, 죽어 있으면 부활 초 — 최대 8줄 22px, 판 높이가 인원만큼이고 미니맵·처치 피드가 그 아래로 따라감 `LayoutBoard`/`KillFeedView.SetTop`) + 미니맵(아군 표시) + 처치 피드 · 벽 너머 아군 표시 · 가운데 큰 글씨: 카운트다운 / "처치당함 · 처치자 [무기] · N초 후 부활" / 승리·패배·무승부 + 다음 경기(또는 로비로) 초
- **맵 2·3** (2026-10-11 사용자 요청 "팀 데스매치용 맵 두 개 더 + 로비에서 선택 + 랜덤", `Editor/Campaign/CampaignBuilder.DeathmatchMaps.cs`): 화물 야적장과 같은 규칙 — 원점 점대칭(s = 1 절반을 짓고 `MP/MBlock` 으로 반대편), 팀당 시작 6 · 개인전 12 · 배회 지점, 줍기 다시 생김, `BuildDeathmatchScene`(레벨 → NavMesh → 액터 → [Deathmatch] → 미니맵 → 경로 검증 → 저장)을 같이 쓴다
  - **폐허 도심 교차로** `L4D_ArenaDowntown`(게임 번호 10 = 팀전, 80×60m, 해 질 녘): 동서 대로(z ±7) × 남북 거리(x ±6), 가운데 분수대(낮은 벽 0.7m, 북·남이 트임)·동상·차. 모서리 건물 넷 — 북서/남동 상가(1층 문 넷 + 골목의 바깥 계단 → 옥상 난간·소총, 안 = 진열대·샷건·구급상자) / 북동/남서 2층 사무실(1층 문 넷, 안쪽 계단(31°) → 2층 = 대로 쪽 절반, 2층 창 높이 0.7~2.1m 로 대로를 내려다봄, 헌팅 라이플). 건물 뒤 골목(z 24~30)·진영 옆 주차장(차·트럭)·대로의 불탄 버스·방벽·드럼통, 판형 방탄복 두 벌(남북 거리, 양 팀에서 같은 거리). 둘레 = 12m 건물 벽면 + 진영 뒤 담
  - **폐공장** `L4D_ArenaFactory`(게임 번호 11 = 팀전, 74×50m 실내, 높이 10m 지붕 + 천창 네 줄): 북·남 벽을 따라 캣워크(높이 3.6, 양 끝 계단 27°, 안쪽 난간 1m, 소총) + 가운데 남북 다리(캣워크를 잇는다, 헌팅 라이플) + 다리 밑 프레스 기계·판형 방탄복 두 벌. 홀 = 컨베이어(0.9m 뛰어넘기, 가운데 끊김)·선반(2.6m)·공작 기계·기둥·지게차, 북서/남동 제어실(창·문 둘, 지붕 = 캣워크와 다리로 이어진 높은 자리, 샷건·구급상자). 지붕은 미니맵을 구울 때 콜라이더를 잠시 끈다(`_minimapHide`)
  - 확인(2026-10-11): 두 맵 경로 검증 OK(52/48 지점 — 처음엔 공장 제어실 지붕 다리가 캣워크 난간에 막혀 2곳 끊김 → 다리를 캣워크 안쪽으로 옮기고 그 자리 난간을 비움), 진영·상가 옥상·사무실 2층·공장 홀·캣워크 촬영, 로비 경유 4 : 4 팀전(도심)·8인 개인전(공장)에서 봇 교전·점수판 머리에 맵 이름
- 봇: `UpdatePvp` 그대로(같은 팀 제외), 배회는 `RoamPoints`(50% 는 무작위 적 쪽으로)
- 개발 명령: `DM`(방식·카운트다운·남은 시간·팀 점수·슬롯별 팀/생존/부활/처치/사망/체력) · `DMMode team|ffa`(방식 바꾸기 + 점수·시간 초기화) · `DMTime 초`(남은 시간) · `DMKill 이름[,me]` · `PvpEnd`(경기 바로 끝내기 — 데스매치 = 시간 0, 배틀로얄 = 나 빼고 모두 처치)
- 확인(2026-10-10~11): 팀/개인 HUD·점수·부활 카메라·아군 피해 없음·경기 끝·줍기 30초 부활(싱글). 에디터 호스트 + 빌드 클라이언트(로비 경유): 클라이언트가 봇에게 죽고 기지에서 부활(0/2 → 체력 100), 클라이언트가 적 봇을 사격해 처치 → 양쪽 점수 같음(도윤 1킬·알파 1점), 클라이언트 점수판·미니맵·처치 피드·결과 화면, 종료 후 함께 로비로

### PVP 로비 (2026-10-11, 사용자 요청 "배틀로얄/데스매치를 위한 PVP 로비 시스템" → 같은 날 "최대 8명, 데스매치 봇 참가 여부", `Scripts/Pvp/PvpLobby*.cs` + `PvpMatch.cs`, 씬 `L4D_Lobby`)
- 들어가기: 메인 메뉴 `PVP 로비`(= `StartHost(PvpMatch.LobbyScene, port, Net.MaxSlots)` — **정원 8**) · 참가자는 평소처럼 `참가`(호스트가 있는 씬 = 로비로 동기화) · 명령줄 `-l4dlobby` · 에디터에서 `L4D_Lobby` 를 바로 Play(자동 호스트, 정원 8)
- **8명**: 정원은 세션 값(`NetSession.Capacity` — 협동 4 그대로, 로비 8)이고 경기 씬도 그 수만큼 스폰한다(`GameFlow.TeamSize`, PVP 씬에서만 — 정원은 `GameFlow.Capacity` NV 로 HUD "플레이어 n/8"). 슬롯 4~7 캐릭터 = 서준·엘리·태오·리나(`SurvivorRoster`, 슬롯 색·목소리, 모델은 슬롯 % 4 를 다시 씀). 복제 구조체는 슬롯 8개(`Net.MaxSlots`): 처치·사망·순위 = `SlotBytes`(ulong 하나에 바이트 8개), `LobbyNet` 닉네임·클라이언트 n0~n7/c0~c7. 배틀로얄 시작 지점은 후보 20곳에서 서로 먼 8곳
- **상태**(`PvpLobby`, in-scene NetworkObject, 서버 권한): 0.25초마다 `NetSession` 슬롯 → `LobbyNet` NV 하나(정원·슬롯별 닉네임·클라이언트 id(클라이언트가 자기 슬롯을 찾음)·사람/준비/브라보 비트·방식·봇·호스트 슬롯·카운트다운 끝·지난 결과 `FixedString512Bytes`) — 값이 같으면 NGO 가 보내지 않는다
  - 참가자: 준비/취소(`ReadyRpc`), 팀 변경(`TeamRpc` — 자기 슬롯만, 상대 팀의 봇·빈자리와 맞바꿈, 상대 팀이 모두 사람이면 못 바꿈). 호스트: 방식(◀ ▶ — 바꾸면 모두 준비 해제)·**봇 참가**(데스매치만, 켬 = 빈자리를 봇이 채움 / 끔 = 사람끼리만 — 바꾸면 준비 해제, `PvpMatch.Bots`. 배틀로얄은 늘 봇이 채움)·아무 슬롯 팀 변경(상대 팀이 사람뿐이면 그 사람과 맞바꿈)·시작(호스트를 뺀 사람이 모두 준비 → 3초 카운트다운, 누가 준비를 풀거나 나가면 취소)·시작 취소
  - 봇을 끄면 시작 조건이 더 붙는다(`PvpLobby.StartBlock`): 사람 2명 이상, 팀전은 양 팀에 1명 이상 — 안내 문구 + 버튼 "인원 부족"
  - **맵 선택**(데스매치만, 호스트 ◀ ▶): 화물 야적장 / 폐허 도심 교차로 / 폐공장 / **랜덤**(`PvpMatch.MapScenes/MapNames/MapDescs`, `LobbyNet.map` — 번호 MapCount = 랜덤, 바꾸면 준비 해제, `PvpMatch.MapChoice` 로 다음 판에도). 랜덤은 카운트다운을 시작할 때 정해(`PvpMatch.ResolveMap` — 지난 판과 다른 맵, `LastMap`) `LobbyNet.mapResolved` 로 모두에게 보이고("랜덤 → 폐공장"), 시작하면 `GameScenes.Choose(방식 번호)` 뒤 그 맵 씬을 로드. 결과표 첫 줄에 맵 이름(`방식 · 맵 · 결과`)
  - 시작 → `PvpMatch`(호스트 정적: `FromLobby`·`Mode`·`BravoMask`·`Bots`, `LastResult` 비움) → `NetSession.LoadScene(GameScenes.Choose(방식))` 로 모두 함께. 팀전 = `Deathmatch` 가 `PvpMatch.BravoMask` 를 `DmNet.bravo` 로 → 모든 피어의 `GameRules.BravoMask`
  - 경기 끝: `BattleRoyale/Deathmatch` 가 `PvpMatch.LastResult`(요약 + 순위표: 배틀로얄 = 등수·처치, 데스매치 = 처치 순·팀·처치/사망)를 쓰고, `GameFlow` 가 재시작 대신 로비 씬을 로드(`PvpMatch.FromLobby`). 종료 화면 문구도 "N초 후 로비로"(`ScoreNet/DmNet.lobby` 로 클라이언트도 앎). 로비는 `GameRules.Reset()` 후 지난 방식·팀을 그대로 보여 준다
- **화면**(`PvpLobbyUI`, 각 피어 로컬 uGUI): 왼쪽 = 방식(호스트만 ◀ ▶)·맵(데스매치 = 호스트만 ◀ ▶, 참가자는 "맵: 이름")·규칙 + 맵 설명·봇 참가(호스트 = 버튼, 참가자 = 글자, 배틀로얄 = "빈자리는 봇이 채웁니다")·맵 미리보기(빌더가 넣은 미니맵 — 방식별 `previews`, 데스매치 맵별 `mapPreviews`. 랜덤은 세 맵을 0.9초마다 돌려 흐리게 + "랜덤 ?", 정해지면 "랜덤 → 맵") / 오른쪽 = "참가자 · 사람 n/8 (봇 m)" + **2열 × 4줄**(팀전 = 알파 / 브라보 열 + 열 머리 "알파 팀 · 사람 n", 개인전 = 슬롯 앞 절반 / 뒤 절반 — 줄마다 팀 색 띠·"하진 · 닉네임"/"도윤 (봇)"/봇을 끈 빈자리 "빈 자리"·호스트/준비 완료/대기 중/봇·팀 변경 버튼(빈 자리엔 없음), 내 줄 강조) + 지난 경기 결과(9줄) / 아래 = 준비(참가자) 또는 경기 시작·"준비 대기 (n/m)"·시작 취소(호스트) + 나가기 + 안내 / 카운트다운 = 화면 전체 어둡게 + 큰 숫자 + 초마다 틱. F10·나가기 = 세션 종료(호스트면 모두 메뉴로)
- 개발 명령: `LobbyHost`(메뉴에서 로비 호스트, 정원 8) · `Lobby`(정원·슬롯·준비·팀·방식·봇·막힌 이유·카운트다운·결과) · `LobbyMode 0|1|2`(호스트) · `LobbyMap 0|1|2|3`(호스트 — 3 = 랜덤) · `LobbyBots 0|1`(호스트) · `LobbyReady 0|1`(각자) · `LobbyTeam [슬롯]`(비우면 내 슬롯) · `LobbyStart [cancel]`(호스트) · `PvpEnd`
- 확인(2026-10-11): 싱글 = 방식 전환·팀 변경(하진 → 브라보) → 시작 → 데스매치에서 그 팀(하진·카터 브라보) → 경기 끝 → 로비 복귀(방식·팀 유지·결과표). 에디터 호스트 + 빌드 클라이언트 = 클라이언트 화면(화살표 숨김·내 줄)·클라이언트 팀 변경(미아 봇과 맞바꿈)·준비 전 시작 막힘·준비 → 카운트다운(양쪽) → 팀 데스매치(위 데스매치 확인) → 함께 로비 복귀·클라이언트 결과표, 배틀로얄도 로비 → 경기 → "7초 후 로비로" → 로비(등수표). 8명(같은 날, 에디터 호스트 + 빌드 클라이언트 2 = 사람 3): 로비 정원 8·2열 화면(호스트/클라이언트), 봇 켬 팀 데스매치 = 4 : 4 8명 스폰·클라이언트 8줄 점수판·"플레이어 3/8"·결과표 9줄, 봇 끔 = "빈 자리" 표시·양 팀 1명 조건 막힘·사람 3명만 스폰·클라이언트 퇴장 → 생존자 디스폰(양쪽)·경기 중 재참가 → 새 생존자 스폰, 혼자 봇 끔 = "2명 이상" 막힘, 배틀로얄 8명이 맵 전체에 흩어져 시작·8위까지 결과표. 협동(테스트 야드)은 그대로 4명·"1/4". 맵 선택(같은 날, 에디터 호스트 + 빌드 클라이언트): 호스트 맵 줄·설명·미리보기 / 클라이언트 "맵: 랜덤"·돌아가는 미리보기, 랜덤 시작 → 카운트다운 "폐허 도심 교차로 (랜덤)" → 양쪽 같은 씬, 다시 랜덤 → 지난 판과 다른 화물 야적장, 개인전 + 폐공장 직접 선택, 결과 "개인 데스매치 · 폐공장 · …", 게임 번호 10 = 도심 팀전

### AI 디렉터 (`AIDirector`)
- **미리 깔린 감염자 / 은신** (2026-10-06 — "다가가야만 스폰" → 맵에 미리 깔려 있어 조심스럽게 접근하거나 루트를 짤 수 있게):
  - `AIDirector.PrePopulate`(서버, 디렉터 활성화 전에도 시작 1초 뒤): 배회 좀비 무리(2~5)를 미리 깐다 — 2026-10-10 부터 미리 깔기를 켠 배회 스폰 구역에 넓이 비례로(아래 "스폰 구역", `prePopulation` -1 자동: 캠페인 24 + 챕터×3, 오픈 미션 44, 그 밖 0. 이전엔 흐름 경로를 따라 / NavMesh 전체에). 세이프룸 +4m·시작 위치 30m 안 제외, 무리 간격 9m(흐름)/16m(맵). 오픈 미션 거점 둥지(`ZombieNest.prespawn`)의 커먼도 시작 때(특수 감염자만 접근 시) → 오픈 미션 약 98마리, 챕터 1 27마리
  - 미리 깐 좀비(`CommonInfected.Placed`)는 디렉터 상한(`maxCommons`)·거리 회수에서 빠지고 홈 주변 5m 만 서성인다(추적이 끝나면 돌아감). 캠페인에서 선두보다 흐름 경로로 70m 뒤에 남겨진 것만 안 보일 때 정리. 맵이 채워져 있으면 생존자 근처에 새로 띄우는 배회 좀비는 절반
  - **경계도**(`CommonInfected.Perceive`): 시야(110°, 가림 없음)에 든 생존자마다 거리에 따라 0.35~3.2/초로 차고(안 보이면 0.3/초로 빠짐) 1 이 되면 발견 비명 + 반경 10m 의 배회 좀비를 0.15~0.7초 뒤 깨운다(한 번만 퍼짐). 0.4 를 넘으면 멈춰서 그쪽을 돌아본다. 시야 거리 18m × 앉기 0.55 × 정지 0.75 × 스프린트 1.3 × 손전등 1.35. 움직임 소리는 시야와 무관하게 즉시: 정지 1.2 / 앉아 이동 2.2 / 걷기·달리기 4.5 / 스프린트 8m. 총성(35m)·근접무기(6m) 소음·피격은 그대로 즉시. 측정: 앉아서 정면으로 다가가면 약 9m 에서 차기 시작해 1초 남짓에 발견
  - 봇: 리더(플레이어)가 앉으면 따라 앉고(스프린트 안 함), 그동안 평온한 좀비는 2m 안일 때만 쏜다(평소 6m)
  - 성능: 평온한 좀비의 애니메이션 평가는 화면 밖이면 0.25초, 카메라 35m 밖이면 1/12초마다(`InfectedVisual.Throttled`)
- 생존자별 긴장도: 받은 피해 ×0.015, 다운 +0.6, 제압 +0.35, 6m 내 처치 +0.02. 4초 뒤부터 초당 0.06씩 감소.
- 템포: `Inactive → BuildUp → (≥0.8) SustainPeak 4초 → PeakFade (<0.3) → Relax 30초 → BuildUp`
- 호드 50~80초마다 10~20마리(시야 밖 1~2곳에서 4초에 걸쳐), 배회 좀비 12마리(25~55m) 유지, 80m 이상 멀어진 좀비 회수, 동시 최대 30(+호드 10).
- 특수 감염자 25~40초마다(최대 2), 패닉 이벤트(기본 3웨이브·12초 간격), 차량 경보(총격 → 60m 소음 + 패닉).
- **스폰 구역 (`SpawnZone`, 2026-10-10 리워크 — 사용자 요청 "정해진 스폰 구간에서만, 에디터에서 기즈모로")**: 감염자는 레벨에 배치된 상자 구역 안의 NavMesh 에서만 나온다 — 배회 유지·미리 깔기·호드/패닉/담즙 호드·특수·탱크 전부. 구역마다 종류 플래그(`SpawnZoneKind` Common 배회(+`prePopulate` 미리 깔기) · Horde · Special · Tank), 크기(x·z 바닥, y = NavMesh 를 찾는 위아래 범위), 가중치. 구역이 없는 종류는 나오지 않는다(경고 한 번). 오브젝트를 끄면 그 구역은 스폰 안 함
  - 에디터 Scene 뷰 기즈모: 종류별 색 상자(탱크 빨강 > 특수 보라 > 호드 주황 > 배회 초록, 바닥 테두리 + 이름·종류 글자, 선택하면 채움), 생존자 시작(`TeamSpawn`) = 하늘색 상자 + 슬롯 번호·방향 화살표, 거점 둥지(`ZombieNest`) = 연두 원(+특수가 깨는 거리 흐린 원), 인간형 캠프(`HumanCamp`) = 적대 빨강/중립 파랑 원
    - **Scene 뷰 Gizmos 토글이 꺼져 있어도 보인다**(2026-10-10 사용자 보고 "범위가 기즈모로 안 보임" — 원인은 Scene 뷰 Gizmos 토글 꺼짐): `Editor/SpawnZoneSceneOverlay.cs` 가 토글이 꺼진 Scene 뷰에만 같은 색·모양을 Handles 로 그린다(정찰대 경로 포함)(켜져 있으면 OnDrawGizmos 가 그리므로 건너뜀). 가려진 테두리는 흐리게, 구역 바닥 가운데 점을 클릭하면 그 구역 선택. 메뉴 `L4DLike/Spawn Zone Overlay (Gizmos 꺼져도 표시)` 로 끄고 켬(EditorPrefs). 진단 `invoke L4D.EditorTools.SpawnZoneBuilder.GizmoInfo`(구역 수·Scene 뷰 Gizmos 토글·스크립트별 기즈모 켜짐)
  - `SpawnFinder.Find(종류, 기준, min, max, 앞쪽 선호, 보여도 허용)`: 그 종류 구역 중 기준(선두 생존자)에서 [min,max] 에 걸치는 곳(없으면 min 밖 가장 가까운 3곳)을 √넓이 × 가중치 × 흐름 경로 앞쪽 선호로 골라 상자 안 무작위 NavMesh 지점 → 세이프룸(+1.5m) 제외, 생존자와 max(8, min×0.8)m 이상, 기준까지 경로가 이어짐(닫힌 셔터·세이프룸 문 너머는 안 됨), 모든 생존자 머리에서 발·머리가 안 보임 → 없으면 보여도 허용일 때 가장 먼 후보. 거리: 배회 25~55 · 호드 20~40 · 특수 20~40 · 탱크 25~45m (디렉터 값)
  - 미리 깔기(`PrePopulate`): 미리 깔기를 켠 배회 구역에 넓이×가중치 비례로 무리를 깐다(시작 위치 30m·세이프룸 4m 안 제외, 무리 간격 9m/오픈 미션 16m, 무리 좀비도 구역 안). 거점 둥지(`ZombieNest`)와 정찰대(`Patrol`)만 구역 밖 정해진 자리에서(오픈 미션, 디렉터 집계 `nest`/`patrol`)
  - 배치: 빌더가 레벨마다 표로(`CampaignBuilder.SpawnZones.cs` — 챕터 1~5 + 오픈 미션, 테스트 야드는 `SpawnZoneBuilder.TestYard`) — 흐름 경로를 따라 구간마다 하나, 옆 공간(골목·매장·정비 통로·컨테이너 통로)은 호드가 쏟아져 나오는 자리, 탱크는 탱크 이벤트·피날레 둘레. 챕터 1 9곳 · 2 9곳 · 3 9곳 · 4 15곳(질주 호드는 양옆 매장 6곳에서) · 5 10곳 · 오픈 미션 17곳 · 테스트 야드 4곳. 시작 세이프룸 문 앞 ~15m·도착 세이프룸 앞은 비움. 씬 빌드가 NavMesh 를 구운 뒤 배치·검증 → 로그 `[L4D] <레벨> spawn zones: N (배회·호드·특수·탱크 수), 도달 NavMesh 평균 x%`(구역별 2m 격자 중 생존자 시작에서 걸어갈 수 있는 NavMesh 비율, 25% 밑이면 경고). 이미 만든 씬에 구역만 넣기: `invoke L4D.EditorTools.SpawnZoneBuilder.AddToScenesNow [main|1~5|6|all]`, 손으로 옮긴 뒤 검증 `…SpawnZoneBuilder.ValidateNow`. ⚠ 씬을 다시 빌드하면 손으로 옮긴 구역은 표대로 돌아간다(다른 씬 내용과 같은 규칙) — 오래 쓸 배치는 표를 고칠 것
  - 확인(2026-10-10): 전 씬 구역 도달 NavMesh 63~100%, 챕터 1 미리 깔기 27마리 전부 구역 안, 시작 앞 호드 표본 200/200 구역 안(숨은 곳 199), 거리 B 디렉터 탱크·헌터·호드 15 = 구역 50 / 밖 0, 오픈 미션 미리 깔기 44 구역 안 + 둥지 38, 착륙장 탱크·호드 표본 100% 구역 안 (탁 트여 숨은 곳 29%)
- `SpawnFinder` 의 공통 검사: 모든 생존자 머리에서 발·머리 시야 체크, 경로 도달성, `FlowPath` 전방 편향. **세이프룸(시작/도착 영역 + 1.5m) 안에는 스폰하지 않는다** (`SurvivorZone.BlocksSpawns` → `SpawnFinder.InNoSpawnZone`, 호드 지터 후 최종 위치도 `AIDirector.Spawn`에서 재검사, 지터는 구역 밖으로 나가면 원래 점). 이전엔 벽에 가려진 도착 세이프룸이 "앞쪽의 숨은 지점"이라 그 앞에서 스폰 후보의 82%가 세이프룸 안이었다.
- 캠페인에서는 `autoActivate=false`이고, 세이프룸을 나가면(`SaferoomExit`) 활성화된다.

### 봇 (`SurvivorBot`, 서버 전용) — 플레이어와 같은 모터/무기(드래그 포함)를 코드로 조종
우선순위: 제압됨(대기) > 다운(권총 사격) > **팀원 구출**(10m 안이면 달려가 밀치기) > 소생 > 회복(HP<40 구급상자 / <50 진통제 / 빈사 팀원 치료) > 전투+추종(대형 슬롯, 15m 이상이면 스프린트, 60m 또는 끼임 시 시야 밖 텔레포트) > 아이템 줍기(리더 12m 이내일 때만).
조준 오차 0.7m가 점점 줄고, 머리를 노릴 확률 30%, 총구 오차 3° 이내일 때만 발사한다. 아이템은 2.1m(플레이어 손 거리) 안이면 줍고, 3초 동안 가까워지지 않으면 그 물건은 30초 포기한다(2026-10-10, 탁자 가장자리에서 영원히 서 있던 버그). PVP 는 따로(`UpdatePvp` — 6장 "PVP 배틀로얄"). 사선에 서 있는 팀원이 있으면 쏘지 않는다(누운 팀원은 무시). 경로는 `NavMesh.CalculatePath` 코너 추종이다(`NavMeshPath`는 Awake에서 생성해야 함).
이름(슬롯 0~3, `SurvivorRoster`): **하진·도윤·미아·카터** — 호스트는 하진, 참가 순서대로 도윤·미아·카터를 인계. 캠페인은 전원 권총으로 시작한다(테스트 야드는 슬롯별 주무기 `TeamSpawn.startPrimary`). 팀 패널에 `이름 · 닉네임` 또는 `이름 (봇)`.

### 오픈 미션 "외곽 농촌 지대" (2026-10-05, MW3 오픈 전투 미션식, `Editor/Campaign/CampaignBuilder.OpenField.cs`)
- **필드**: 320m Unity Terrain (플레이 영역 ±140m, 보이지 않는 벽 ±141, 밖은 나무 숲 + 높아지는 둑). 높이 = 완만한 fbm 언덕 + 급수탑/통신 기지 언덕 + 가장자리 둑, 도로(아스팔트/흙길 칠)와 거점 자리는 평평하게 다듬는다. 흙/풀/마른 풀/아스팔트 4레이어(이음새 없는 잡음 텍스처를 코드로 생성, 매끈함은 `ConstantOnly` — 기본값(텍스처 알파)이면 거울처럼 하얗게 보인다). ⚠ 2026-10-10 발견: 지형 데이터·레이어 에셋을 **지우고 다시 만들면 칠(알파맵)이 저장되지 않아** 저장된 지형이 전부 풀이었다(도로·흙길·밭 칠이 안 보임) → 이제 있는 에셋을 그 자리에서 고친다. (2026-10-10 오픈 미션을 다시 빌드해 칠이 보인다.) ⚠ 지형 데이터·NavMesh 에셋은 바이너리인데 git 줄바꿈 변환이 걸려 커밋된 지형이 3바이트 깨져 있었다 → `.gitattributes` 에 `*TerrainData.asset binary`·`*NavMesh.asset binary` 지형 데이터는 씬마다 따로(`_terrainAsset`: 오픈 미션 `L4D_OpenField_TerrainData` / 배틀로얄 `L4D_BattleRoyale_TerrainData`) 흐린 해 질 녘 + 안개(100m 너머가 지워져 거점 둥지가 생기는 게 안 보임). NavMesh 는 복셀 0.25 로 구워 ~10초
- **거점** (2026-10-07 부터 통신 기지 = 약탈자 캠프, 주유소 = 중립 생존자 — 위 "인간형 적"): 출발 지점(S, 군용 트럭 검문소·보급·`SaferoomExit` 로 나가면 디렉터 활성) · 급수탑 언덕(SW) · 농장(E: 헛간·사일로·농가·밭·트랙터) · 주유소(교차로 NE: 캐노피·매점·경보차) · 마을 6채 + 교회(W) · 통신 기지(N 언덕: 울타리·철탑·관리동 = 좋은 보급, 선택) · 추락 헬기(S) · 헬기 착륙장(NW). 집은 `House`(문 = 로컬 +z, 기초를 땅속 1m, 박공 지붕은 기울인 부모로 마름모를 눌러 삼각형)
- **목표**(`MissionObjective`, 순서 자유, 상태·진행도 복제): A 농장 발전기 = 홀드 4초 → 3웨이브 패닉 + 투광등/발전기 소리 · B 교회 중계기 = 홀드 3초로 시작 → 16m 안에 서 있는 생존자가 있는 동안 45초 업로드(무한 패닉, 아무도 없으면 멈춤 + 경고) · C 급수탑 안테나 = 홀드 8초(무방비). 완료 표시(`activeVisual`)는 꺼진 채 저장되고 상태로 켠다. 포커스 점은 장치 높이(+0.9m)
- **둥지**(`ZombieNest`): 생존자가 처음 80m 안에 오면 커먼 6~14 + 특수 하나(농장 부머·마을 헌터·급수탑 스모커)를 한 번 깐다. 디렉터 `despawnDistance` 를 110m 로 늘려 바로 회수되지 않게. 디렉터는 FlowPath 없음(앞쪽 편향 0), 배회 14·상한 40·호드 70~110초·특수 30~50초
- **탈출**: 목표 3개 완료 → 착륙장 신호 상자(`FinaleRadio`, 목표를 다 끝내야 쓸 수 있음, 홀드 2초) → `FinaleController`(`helicopter`, `secondTank=false`): 호드 50초 → 탱크 → 헬기 접근 16초(로터 루프 `heliRotor` 합성, `Spinner` 로터) → 착륙 지점 탑승 구역(`RescueZone` 20×20)에 서 있는 전원 → `GameFlow.End(true)` → "미션 완료" → 미션 재시작. `OpenMission.Awake` 가 캠페인 이월 상태를 지운다
- **HUD**(`MissionHUD`, HUD 캔버스 아래): 왼쪽 위 목표 목록(□ 대기 / ▶ 진행 % (멈춤) / ■ 완료, 마지막 줄 = 탈출 단계와 남은 시간), 목표/착륙장 마커(방향·거리, 화면 밖·뒤쪽이면 가장자리, 겹치면 옆으로). 제목 카드 "오픈 미션 / 외곽 농촌 지대", 결과 "미션 완료! 헬기로 탈출했다"
- 시작 장비: 권총 + 슬롯별 주무기(SMG/샷건/소총/SMG), 출발 지점에 탄약·진통제 2·구급상자 2·헌팅 라이플·도끼·방망이
- **정찰대**(2026-10-10, 사용자 요청 "돌아다니는 좀비 무리와 중립/적대 무리, 명칭은 정찰대", `Scripts/Director/Patrol.cs` + `Editor/Campaign/CampaignBuilder.Patrols.cs`): 정한 경로를 따라 맵을 도는 무리 — 미션 시작 1.5초 뒤 스폰, 서버 전용 로직(대원은 각자 네트워크 스폰된 좀비/인간형 적이라 따로 복제 없음)
  - 배치(`OpenFieldPatrols`, "Patrols" 루트): 좀비 정찰대_동서도로(10마리, 마을 동쪽 ↔ 교차로 ↔ 농장 입구 왕복 141m) · 좀비 정찰대_남동들판(8마리, 추락 헬기 둘레 순환 165m) · 약탈자 정찰대_북쪽(3명 소총·SMG·산탄, 통신 기지 남문 → 북쪽 간선 → 착륙장 앞 왕복 112m) · 중립 정찰대_서쪽(3명 SMG·권총·헌팅, 교차로 → 마을 동쪽 → 중앙 서쪽 들판 순환 202m). 출발 지점에서 40m 넘게
  - 이동: 대열 중심점이 경로(지점 사이는 NavMesh 길)를 걷고(좀비 0.9 · 사람 1.3 m/s) 대원은 대열 자리를 따라간다 — 좀비 = 앞뒤로 긴 타원 안 무작위 + 느린 흔들림(`CommonInfected.Patrolling` → 평온할 때 서성이지 않고 `Home` = 대열 자리로), 사람 = 좌우 번갈아 한 줄(`HumanNPC.Patrolling/PatrolPoint` → 평소(Idle)에 대열 자리로 걷고 걷는 쪽을 봄). 처지면 1.2~1.6배로 따라잡는다. 왕복은 끝에서 초당 90° 로 돌아선다
  - 멈춤(`Patrol.Hold`): 교전 = 사람 대원이 경계·교전·수색 중(멈춰 싸우고 끝나면 다시 걷는다) / 추적 = 좀비가 전부 추적 중(중심점은 그 자리에 — 좀비는 추적을 포기하지 않으므로 추적에 들어간 대원은 대열에서 빠진 것) / 기다림 = 평온한데 자리에서 7m 넘게 처진 대원 / 해산 = 전멸(다시 생기지 않음)
  - 좀비 대원은 미리 깐 좀비(`Placed`)라 디렉터 상한·거리 회수에서 빠지고, 스폰 구역 밖이어도 된다(`AIDirector.SpawnCalm(…, patrol: true)` → 집계 `SpawnedFromPatrol`). 인간형 대원은 정찰대마다 다른 무리 번호(중립이 도발당하면 그 정찰대만 적대)
  - 기즈모: NavMesh 길 + 25m 마다 방향 화살표(왕복이면 양쪽) + 경로 지점(출발 = 큰 원) + 이름(`정찰대 · 좀비 10 · 왕복`), 색 = 좀비 연두(둥지와 같은 "고정 좀비 무리") / 약탈자 분홍빨강 / 중립 파랑(캠프와 같은 색). 플레이 중엔 중심점과 대원까지 선. Gizmos 가 꺼져도 오버레이가 같은 모양, `LevelSnapshot` 지도에도 경로
  - 빌드: `Build Open Mission` 이 구역 다음에 배치 + 검증 → 로그 `[L4D] OpenField patrols: 4 (좀비 2 · 약탈자 1 · 중립 1), 경로 OK`(구간마다 NavMesh 길 + 출발 지점에서 닿는지). 이미 만든 씬에 정찰대만 = `invoke L4D.EditorTools.CampaignBuilder.AddPatrolsNow [nosave]`(열린 씬에 저장 안 한 수정이 있으면 중단 — `nosave` = 열린 오픈 미션 씬에 넣기만)
  - 확인(2026-10-10): 4개 모두 스폰·이동, 좀비 정찰대가 길 앞의 생존자를 발견 → 전원 추적·공격 → 중심점 정지(추적), 중립 정찰대가 한 줄로 걷는 쪽을 보며 이동(근접 촬영)·생존자를 보고 경계 후 재출발, 약탈자 정찰대 교전(정지) → 생존자가 사라지자 평소로 → 처진 대원 기다림 → 재출발 → 경로 끝에서 돌아섬, 좀비 정찰대와 주유소 중립 캠프의 교전, 전멸 시 해산, 디렉터 집계 patrol=18 · 구역 밖 0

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
- **챕터 진행** (`Campaign` 정적 상태 + `ChapterInfo`): 클리어 시 `GameFlow.End(true)` → `Campaign.CompleteChapter()`가 팀 상태(체력/임시/흑백 횟수/주무기·탄약/권총 탄/구급·진통제/장비)와 누적 통계 저장 → 7초 뒤 `ChapterInfo.nextScene` 로드 → 새 챕터의 `ChapterInfo.Start`(실행 순서 1000, 기본 무기 지급 뒤)가 적용. 사망자는 50HP 권총, 다운 상태였던 생존자는 1+임시 29. 전멸하면 같은 챕터를 챕터 시작 상태로 재시작. 피날레 클리어 → "캠페인 완료"(누적 통계) → 12초 뒤 챕터 1, 상태 초기화. 에디터에서 챕터를 바로 플레이하면 이월 없이 기본 상태.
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
- **연동 지점**: `WeaponHandler`(총성, 착탄 살/헤드샷/콘크리트/금속, 재장전 시작→60%→완료, 샷건 탄 넣기+펌프, 발사 후 펌프 `cycle`, 빈 탄창, 꺼내기, 밀치기 휙/퍽) · `SurvivorAudio`(발소리 1.4~3.2걸음/초, 착지, 파쿠르 짚기/슬라이딩, 신음/큰 피해/다운/사망/제압 도움 요청 반복/담즙 구역질/소생, 치료·소생 부스럭 루프. 목소리는 Low/High 두 벌 × 캐릭터별 피치: 하진 Low 1.04, 도윤 Low 0.88, 미아 High, 카터 Low 0.95) · `CommonInfected`(배회 신음 4~10초, 추적 으르렁 1.3~3초, 발견 비명, 공격, 경직, 사망+시체 쿵, 머리 날아감) · 특수 감염자(주기적 경고음, 헌터 도약 비명/덮침/할퀴기, 부머 구토/폭발, 스모커 기침/혀/끌기 루프, 탱크 포효/발소리/펀치/바위) · `AIDirector.SpawnMob`(호드가 오는 방향에서 함성) · 차량 경보 사이렌 · 세이프룸 문 삐걱/쾅 · 셔터 모터/정지 · 버튼 · 줍기 · HUD 헤드샷 틱.
- `WeaponData.sounds`(`WeaponSounds`)는 스탯과 달리 **매 빌드 덮어쓴다**.
- **총성 = 가까운 층 + 먼 층** (2026-10-12 사용자 요청 "먼 총성도 들리게 거리 늘리고 먼 총성 소리", `Sfx.PlayGunshot` — 사격·원격 `ShotRpc`·인간형 적이 부른다): 가까운 층 = 기존 `fire`(크랙·폭음, 100~160m) / 먼 층 = `WeaponSounds.fireFar`(합성 `DistantShot`: 크랙 없이 고역이 깎인 둔탁한 퍽 + 낮은 쿵 + 먼 지형 메아리 3~5번 + 길게 굴러가는 저역, 2.2kHz 아래, 소리 중심 300~560Hz — 가까운 총성 5.7~7.7kHz) — 25~30m 부터 커져 75~90m 에서 가까운 층과 바뀌고, (40m/거리)^0.75 로 천천히 줄다 최대 거리의 75% 부터 0. **음속(343 m/s)만큼 늦게** 재생(최대 2초), 내가 쏜 총엔 먼 층 없음, 보이스가 모자라면 먼 층부터 끊김(우선순위 60, 가장 오래된 것 끊기)
  - SoundDef 거리 곡선 필드(`Sfx.RolloffAt`): `falloff`(감쇠 지수, 기본 0.85) · `fadeOutFrom`(최대 거리의 이 비율부터 0, 기본 0.5) · `fadeInFrom/To`(페이드 인 — 그 안에서는 재생 자체를 안 함). 롤오프 곡선은 이 함수를 표본으로(로그 간격 + 페이드 인 구간 촘촘히)
  - 먼 층 최대 거리: 권총·SMG 300m · 샷건 380m · 소총 520m · 헌팅 700m · 벡터(소음기) 100m. 측정(`DevTools.GunshotTest`, 5m 대비 피크): 소총 50m −15.6 · 100m −23.5 · 200m −28.1 · 300m −30.7 · 450m −38dB / 권총 100m −24.8 · 200m −29.3dB(300m 무음) / 샷건 300m −31.8dB / 헌팅 450m −32.7 · 600m −38.4dB / 벡터 45m −23.7 · 80m −28.6dB → 실제로 들리는 거리 약 권총·SMG 270 · 샷건 350 · 소총 480 · 헌팅 650 · 벡터 90m (예전엔 90~140m). 배틀로얄에서 봇 교전이 137~357m 밖에서 0.4~1.04초 늦게 들리는 것을 소리 기록으로 확인. 벽에 가리면 −5dB + 1.4kHz 로우패스 더. AI 가 듣는 거리(`Noise.Emit` 35m, 벡터 14m)와는 별개
- **볼륨 설정** (2026-10-03, `GameSettings`, PlayerPrefs `l4d.vol.*`): 전체 = `AudioListener.volume` / 효과음 = `Sfx` 보이스(`Voice.bus = Sfx`, `Apply` 에서 곱함) / 환경음 = `MusicDirector` 앰비언스 레이어 + `AmbientSound`(`Sfx.Loop(..., Bus.Ambience)`) / 음악 = 음악 레이어·심장박동·스팅어. 배율은 페이드와 별개로 출력에 바로 곱해 슬라이더가 즉시 반영된다

### ESC 메뉴 / 설정 (2026-10-03)
- `PauseMenu`(HUD 오브젝트, 빌더가 붙임): Esc 로 열고 닫는다. 열려 있거나 막 닫힌 프레임엔 `PauseMenu.BlocksInput` 으로 조작 입력 차단(PlayerController/Interactor), HUD 캔버스 숨김, 커서 해제. **혼자 호스트 중(또는 오프라인)일 때만 `Time.timeScale = 0`**, 다른 플레이어가 있거나 클라이언트면 게임은 계속 진행("온라인 게임은 멈추지 않습니다"). 메인 메뉴로 = `NetSession.Leave`
- `SettingsPanel`(ESC 메뉴·메인 메뉴 공용): 소리 탭(전체/효과음/환경음/음악, 기본값) / 조작 탭(마우스 감도 0.2~3x, Y축 반전, 키 설정 19개 + 기본값). 감도·반전은 가상 입력(SimActive) 중엔 무시(테스트 재현성)
- 키 설정: 버튼 클릭 → Input System `PerformInteractiveRebinding`(맵 비활성 중), Esc = 취소, 다른 동작과 겹치면 그 동작에 이전 키를 줘서 맞바꿈. 저장은 `"액션:바인딩번호=경로;"` 문자열(PlayerPrefs `l4d.bindings`) — 액션을 코드로 매번 만들어 바인딩 GUID 가 바뀌므로 Input System 오버라이드 JSON 은 다시 불러올 때 맞지 않는다. 메뉴 키 Esc 는 고정. 이동(WASD)은 2DVector 합성의 부분 바인딩(이름 Up/Down/Left/Right, 대소문자 무시로 찾음)
- 취소에 쓴 Esc 를 누르고 있는 동안은 메뉴의 Esc 처리를 막는다(`SettingsPanel.BlocksEscape`) — 액션을 다시 켤 때 눌린 Esc 가 새 입력으로 들어와 메뉴가 닫히던 문제
- HUD 프롬프트/접속 상태의 키 표시는 `GameInput.KeyName`(바꾼 키를 따라감)

## 7. 빌더 / 데이터 흐름
- `L4DSceneBuilder.BeginScene` → `NewScene` → `WeaponFactory.BuildAll` → `InfectedFactory.BuildAll`(+`SpecialFactory`, 감염자/바위 프리팹에 NetworkObject+NetworkTransform) → `NetBuildUtil.BuildAll`(생존자·떨군 무기 프리팹, NetworkManager 프리팹, 네트워크 프리팹 목록, 프리팹 해시) → `AudioFactory.BuildAll`(없는 WAV만 합성 + SoundBank) → 레벨 → `BakeNavMesh`(Level 자식, Default 레이어, 에셋 저장) → (캠페인) `ValidateRoute` → `BuildActors`(TeamSpawn·로컬 카메라/리스너/MusicDirector/HUD/포스트 + `[Game]`(GameFlow/GameStats/NetEvents)·AIDirector, **생존자는 배치하지 않음**) → (캠페인) `ChapterInfo` + `TuneDirector` → `SaveScene`(NetworkBehaviour 에 NetworkObject 부착 → 저장 → 빌드 목록: 메뉴, 챕터 1~5, 테스트 야드 → 해시 생성 후 재저장)
- ⚠ `EditorSceneManager.NewScene`은 방금 만든 에셋의 메모리 인스턴스를 언로드한다. **데이터 생성은 NewScene 뒤에** 해야 한다.
- 무기, 좀비, 특수 감염자의 모양은 코드(Factory)에서 정의한다. 모양이나 레벨을 바꾸려면 빌더 코드를 고치고 재빌드한다.

## 8. 에이전트용 테스트 도구 (Unity를 백그라운드에 둔 채 조작)

**ClaudeBridge** (`Assets/_L4D/Editor/ClaudeBridge.cs`): `Temp/ClaudeBridge/cmd.txt`를 폴링하고, 결과는 `result.txt`, 콘솔 로그와 컴파일 에러는 `console.log`에 남긴다.
명령은 `refresh | resolve(manifest 변경 후 패키지 재해석) | reimport <에셋>(디스크에서 강제로 다시 읽기) | menu <경로> | play | stop | open <씬>(열린 씬에 저장 안 한 수정이 있으면 거부) | shot <png> | invoke <Type.Method> [인자] | status | clearlog`이다.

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

**클라이언트 여러 개**: `PB_DIR=$PWD/Temp/PlayerBridge2 Tools/Claude/run_player.sh …` / `PB_DIR=… Tools/Claude/pb.sh …` 로 두 번째 플레이어(브릿지 폴더만 다르게)

**멀티 루프:** (빌드가 낡았으면 `menu L4DLike/Build Player (Windows Dev)`) → 에디터 `open 챕터` + `play`(자동 호스트) → `run_player.sh -l4dclient 127.0.0.1 -l4dname 테스터` (~15초 뒤 슬롯 인계) → 양쪽 `invoke L4D.DevTools.NetStatus/TeamInfo` 로 비교, 클라이언트 조작은 `pb.sh`, 호스트 조작은 `ub.sh` → `pb.sh quit`. 반대로 빌드를 호스트(`-l4dhost`)로, 에디터는 `open L4D_Menu` + `play` + `invoke L4D.DevTools.Join 127.0.0.1` 로 클라이언트 쪽을 에디터에서 볼 수 있다. `sync.sh` 로 에디터 플레이가 멈추면 클라이언트는 메뉴로 돌아가므로 `pb.sh "invoke L4D.DevTools.Join 127.0.0.1"` 로 재접속

**DevTools** (`invoke L4D.DevTools.X 인자`, 인자는 문자열 하나)
- 네트워크: `NetStatus`(역할·클라이언트·RTT·조종자) · `TeamInfo`(생존자별 조종자/소유자/손전등/위치/체력/무기) · `Join ip[:port]` · `Host [챕터]` · `Leave` · `SetName 닉`
- **게임 상태를 바꾸는 명령(스폰/피해/승리/봇/디렉터 등)은 호스트에서만 효과**가 있고, 입력·카메라·`Report`·`Interactables`·`GoToInteractable 이름` 은 각자 자기 생존자 기준
- 입력: `Move x,y` · `Look dx,dy`(프레임당) · `Hold/Release/Press 액션명[,…]`(Fire, Aim, Sprint, Crouch, Jump, Reload, Interact, Shove, Slot1~5 …) · `Clear` · `SetYaw yaw,pitch` · `AimAt x,y,z`
  - **브릿지 명령은 ~0.5초 지연**이라 짧은 타이밍은 `After 초,Hold|Release|Press|Move,인자`(게임 시각으로 예약, Move 인자는 `0;1`)로. 예: `Hold Sprint` + `Move 0,1` + `After 0.5,Hold,Crouch` = 달리다 슬라이딩
  - 짧은 동작 검증: `Trace 초[,스크린샷 접두어|frames[,진행도;…[,생존자 이름]]]` → `TraceDump` (매 프레임 위치·파쿠르 종류:진행도·접지·캡슐 높이·속도·실패 이유·Space 홀드, 파쿠르 진행도가 넘을 때 `접두어_n_종류_진행도.png` 저장. 이름을 주면 원격 생존자의 표현을 기록) · `Ray x,y,z,dx,dy,dz[,거리]`(맞은 콜라이더·지점·바운즈)
- 상태: `Report`(aimYaw/twist = 총구 방향과 몸-총 각도차, holstered/drag, 끄는 중이면 dragDist, 파쿠르 `pk=종류:진행도 pkFail=마지막 실패 이유 ccH cc=on|off` 포함, `TeamInfo` 에도 생존자별 pk/ccH) · `Probe` · `Status` · `Zombies` · `Targets` · `Bots` · `Specials` · `Director` · `Progress` · `VisibleCommons`
- 조작: `Teleport` · `TeleportTeam`(원격 플레이어는 소유자에게 요청) · `Give pistol|smg|shotgun|rifle|hunting|axe|bat|machete` · `SpawnHorde n` · `SpawnCommonAt x,y,z[,yaw]` · `Dismember armL|armR|legL|legR|arms|legs|all[,n[,skip]]`(가까운 순 skip 건너뛰고 n 마리 부위 절단) · `HurtPart 부위,원래피해[,n]`(부위 총알 피해 → 체력/절단 출력) · `Limbs [n]`(체력·잘린 부위·부위별 누적 피해) · `KillAll` · `KillSpecials` · `Mob n` · `Panic` · `Special hunter|boomer|smoker|tank,거리` · `FaceSpecial` · `Hurt n` · `ReviveSelf` · `DownBot 이름` · `BotsActive 0|1` · `DirectorActive 0|1` · `NoFail` · `UseNearest` · `TimeScale`
- PVP 배틀로얄: `BR` · `BRSkip` · `BRKill 이름[,me]` (위 6장 "PVP 배틀로얄") · 데스매치: `DM` · `DMMode team|ffa` · `DMTime 초` · `DMKill 이름[,me]` · 로비: `LobbyHost` · `Lobby` · `LobbyMode n` · `LobbyMap n` · `LobbyBots 0|1` · `LobbyReady 0|1` · `LobbyTeam [슬롯]` · `LobbyStart [cancel]` · 경기 끝내기 `PvpEnd` (6장 "PVP 데스매치"·"PVP 로비") · `Interactables` 의 `shown`(모양이 보이는가 — 다 주운 줍기가 각 피어에서 숨었는지)
- 오픈 미션: `Mission`(목표별 상태/진행도/멈춤, 둥지 발동 수, 탈출 단계) · `MissionDone n|all`(목표 강제 완료) · 탈출 단계는 `Finale`/`FinaleSkip` · 목표 앞으로 이동은 `GoToInteractable Objective_A|B|C|FlareCrate` (포커스는 바라보는 방향 기준이라 `AimAt` 으로 장치를 볼 것)
- 캠페인: `Chapter n`(챕터 씬 로드, 이월 유지, 6 = 오픈 미션) · `Win`(강제 클리어 → 다음 챕터) · `Carry`(이월 상태 + 누적 통계) · `Finale` · `FinaleSkip`(현재 단계 즉시 종료) · `PathTest x,y,z`(플레이어→지점 NavMesh 경로 상태, 문이 막는지) · `SpawnScan n`(호드 조건으로 스폰 지점 n개 표본 → 세이프룸 안 개수) · `SaferoomZombies` · `Obstacles`(carving 장애물 상태) · `Progress`(문/게이트/질주/경보차/피날레/패닉)
- Scene 뷰 촬영: `invoke L4D.EditorTools.SpawnZoneSceneOverlay.CaptureSceneView repaint` → 다시 `… 경로.png`(Scene 뷰 창의 백버퍼를 읽어 다른 창에 가려져 있어도 찍힘 — 화면 픽셀 읽기는 앞 창이 찍혔다). `top`(구역 전체를 위에서, 지금 시점 기억) / `restore`(기억한 시점으로) / `gizmos`(Gizmos 토글 뒤집기) — 사용자의 시점·토글은 촬영 뒤 되돌릴 것
- 맵 검증: `L4D.EditorTools.LevelSnapshot.Capture 경로.png` — 열린 씬을 위에서 본 지도를 **CPU 로 그림**(2026-10-10 — 카메라 렌더는 GPU Resident Drawer 를 켠 뒤 지오메트리가 검게, NavMesh 가 분홍으로 나왔다): 흐름 경로 높이 범위의 NavMesh(파랑=낮음 → 노랑=높음) + 10m 격자(50m 마다 진하게, 좌표 숫자) + 흐름 경로(빨강, 시작 초록/끝 파랑) + 세이프룸(흰 테두리) + **스폰 구역**(종류별 색 테두리 + 번호) + 생존자 시작(하늘색 점) + 거점 둥지·인간형 캠프(원) + 정찰대 경로(기즈모 색 선, 출발 = 점). 반환에 지도 좌표 범위·px/m·구역 수
- 스폰 구역: `SpawnZones [종류]`(구역별 종류·크기·켜짐·나와의 거리·NavMesh 표본 성공률·지금까지 나온 수) · `SpawnScan [horde|common|special|tank[,n]]`(그 종류의 디렉터 조건으로 n 번 뽑아 찾은 수·숨은 수·구역 밖·세이프룸 안·구역별 횟수) · `DirectorSpecial hunter|boomer|smoker|tank`(디렉터 경로 = 구역에서 특수/탱크, 위치·구역 안·숨음) · `Population` 에 `spawnedInZone/outsideZone/nest/patrol`(디렉터가 띄운 감염자가 구역 안/밖/둥지/정찰대) — `SpawnHorde`·`Special`·`SpawnCommonAt` 은 테스트용이라 구역과 무관하게 정한 자리에
- 정찰대: `Patrols`(정찰대별 종류·살아 있는 대원/처음 수·멈춘 이유(교전/추적/기다림/해산, 없으면 이동)·경로 진행 %/길이·중심점·나와의 거리·대원별 상태@중심점 거리) · `PatrolGo n[,거리]`(정찰대 n 의 가는 쪽 앞 거리(기본 25m)로 순간이동해 정찰대를 바라봄, 호스트) — 대원 근접 촬영은 `View 7,2.5,3,1,0,-3,npcN`(`Humans` 순서)
- 성능: `Profile 초` → `ProfileResult [개수[,글자]]`(프로파일러 창 없이 시간 마커 전부를 ProfilerRecorder 로 — 프레임당 ms 큰 순, 포함 시간이라 부모·자식이 겹침, [Jobs] 는 여러 스레드 합이라 무시) / `ProfileKeys`(핵심만: PlayerLoop·SceneView/GameView.Render·스크립트·메인 카메라·그림자·스키닝·컨스트레인트·물리) · `RenderCensus`(켜진 렌더러 무리별 수·스킨드·MPB·그림자·보임·삼각형, 생존자는 모델별 + 그림자 조명 + 카메라 시야 거리·안개·그림자 거리·단계) · `Perf shadows|cascades n|survivors|infected|humans|nature|props|charshadows|mpb [0|1] | reset`(끄기 실험 — cascades 는 URP 에셋 값이라 끝나면 반드시 reset) · `RendererInfo 무리[,n]`(렌더러 설정 비교) · 에디터 `invoke L4D.EditorTools.SpawnZoneSceneOverlay.CaptureSceneView maxgame|unmaxgame`(Game 뷰 최대화로 Scene 뷰 비용 비교 — 끝나면 unmaxgame). 측정 순서: 에디터는 Scene 뷰 비용이 섞이므로 실제 수치는 개발 빌드(`run_player.sh -l4dhost -l4dchapter 6` + `pb.sh`)에서. 빌드는 드로우콜 카운터가 0(프로파일러 연결 시만)
- 빌드 드로우콜: 개발 빌드는 `Draw Calls Count` 가 0 으로 온다(`DevTools.ProfilerOn 1` 로 프로파일러·바이너리 기록을 켜도 0 — 에디터나 프로파일러 연결 때만) → 빌드는 SetPass·삼각형·카메라별 렌더 CPU(`ProfileResult n,RenderSingleCameraInternal`)로 비교하고 드로우콜 수는 에디터 같은 시점에서 센다
- 렌더링: `RenderStats 초` → `RenderStatsResult`(평균 드로우콜(에디터)·SetPass·삼각형·프레임·메인 스레드, GRD 여부. 개발 빌드는 드로우콜 0 — 프로파일러 연결 시만) · `TeleportGround x,z[,yaw,pitch]`(땅 위로 + 카메라 방향, 고정 시점) · `DespawnInfected`(시체 없이 전부 제거, 측정용)
- 애니메이션 편집기: `AnimEdit open|close`(게임 안, F9 과 같음) · `AnimEditDo 명령`(위 6장 "애니메이션 편집기"의 명령)
- 인벤토리: `Gear`(모든 생존자 장비·방어막) · `Gear list` · `Gear 장비이름[,생존자]`(착용, 호스트) · `Gear clear[,생존자]` · 에디터 `invoke L4D.EditorTools.GearFactory.RunNow [reset]`
- 무기·재장전: `Ammo 탄창[,예비]`(지금 든 무기) · `Casings`(종류별 살아 있는 탄피 수) · `GunRig`(지금 든 총의 장전 손잡이 부품: 꺾임·당김·부품별 로컬 위치 — 사격 왕복·재장전 확인) · `ReloadPose p|off`(재장전을 진행도 p 에 멈춤 — 팔·장전 소품·손잡이·탄 표시 촬영, 반환에 tac(전술 재장전)/fold/pull/magShown. 전술 재장전은 먼저 `Gear Belt_Ammo`) · `Scope`(조준경 진행도·FOV·카메라/눈 위치·감도) · 에디터 `ReloadPropFactory.RunNow [reset|reset:무기]` · `SurvivorAnimationBuilder.RegenerateReload 무기` · `WeaponFactory.ApplyScopesNow` · `HumanoidProbe.BlendShapes 프리팹[,렌더러[,셰이프]]` / `BlendFrames 프리팹,렌더러,번호`(프레임별 무게·움직이는 정점) / `Parts 프리팹,이름;이름`(총 루트 기준 부품 위치·축) · `ModelSnapshot.CaptureBlend 프리팹,렌더러,번호,w1;w2…,png`(블렌드 무게별 촬영 — 편집 모드 스킨드 메시는 무게가 바로 그려지지 않아 CPU 로 섞은 사본을 찍는다)
- 레벨 찾기: `Find 이름일부[,개수[,x,z,반경]]`(오브젝트·콜라이더 바운즈·지형 높이)
- 인간형 적: `SpawnHuman hostile|neutral[,pistol|smg|shotgun|rifle|hunting[,수[,거리]]]`(카메라 앞, 한 번에 스폰한 무리는 같은 groupId) · `Humans`(진영·적대·행동·체력·무기·탄·목표·경계도·조준·위치) · `KillHumans` · `ZombieTargets [n]`(가까운 좀비의 상태·생존자 목표·인간형 적 목표·거리) · `View x,y,z,높이,npc0`(인간형 적 n 번째를 찍는 확인 카메라)
- 감염자: `Population`(미리 깐/디렉터가 띄운, 평온/추적, 미리 깔기 목표) · `Awareness [n]`(가까운 좀비의 거리·위치·경계도·상태, `*` = 나를 의심 중)
- 하이라이트: `Highlight`(포커스, 근처 줍는 물건 수, 그리는 대상별 세기·부품·정적 배칭 여부)
- 동작 클립: `BakeActionClips [이름 앞부분]`/`BakeActionStatus`(위 굽기) · `Prone 1|0`(그 자리에서 엎드리기/해제) · `Supine [crunch,lift,center]`(등을 댄 자세의 상체 각도·총 들어 올림·가슴 가운데 비율) · `PoseMuscles [필터]`(첫 호출로 다음 프레임 클립 평가 직후(보정 전) 자세를 잡고, 다시 부르면 머슬 값·몸 위치/회전) · 에디터 `invoke L4D.EditorTools.SurvivorAnimationBuilder.ClipMuscles 클립경로,필터`(클립 첫 키 값) — 둘을 비교해 Playable 평가와 클립이 다른지 본다
- 생존자 애니메이션: `AnimSet [번호|이름|next|default]`(이동 클립 세트 후보 전환·목록, F8 과 같음) · `AnimDemo …`/`AnimDemoStatus`(세트 × 동작 비교 프레임 촬영, 동작 = idle/walk/run/sprint/crouch + 조준 이동 aimF/aimFR/aimR/aimBR/aimB/aimBL/aimL/aimFL(+`_walk`) — 카메라를 돌려 모두 같은 레인으로 움직임) · `Anim [이름]`(클립 재생 상태) · `AnimMode clip|raw|procedural`(비교용 전환, raw = 차분한 걸음 보정 끔) · `Gait [g,bob,crouch,lift,calm[,dip,gun]]`(차분한 걸음 값 조회/변경) · `FootSlipResult` 는 골반·총 높이 흔들림(cm)·두 발이 다 뜬 비율도 · `FootSlip 초` → `FootSlipResult`(디딘 발(낮은 발이 발목+3cm 안) 수평 미끄러짐 m/s, 디딘 비율, 몸 속도) · `FootLog`(마지막 측정의 프레임별 발 위치) · `View front|back|left|right|x,y,z[,높이[,오른쪽,앞]][,이름]`(몸 기준 위치에서 찍는 확인 카메라 + 조명, 스크린샷이 이 시점) · `View hands,x,y,z`(두 손 가운데) · `View off`. 빌더 진단은 `invoke L4D.EditorTools.SurvivorAnimationBuilder.BuildNow [reset]` · `…AnalyzePack cmu|kaykit|kevin [파일]`(팩 FBX 별 루프·속도·이동 방향 — kaykit/kevin 은 클립 목록을 덮으니 끝나면 BuildNow) · `…MeasureOn 클립FBX,클립[,모델]`(하진에 입혀 잰 속도·위상·이동 방향) · `…ProbeClip 경로,클립[,모델]` · `…Hierarchy 경로`(뼈·테이크)
  - 테스트 화면은 어두운 테스트 야드에서 `View` 의 조명으로 찍는다. 다른 생존자를 찍을 때 반투명해 보이는 건 메인 카메라의 가림 페이드
- 휴머노이드/총 진단: `HumanoidProbe.Probe 프리팹`(머슬 +0.5 별 손발 이동) · `HumanoidProbe.Bones Survivor_도윤`(플레이 중 본 위치) · `HumanoidProbe.Gun Survivor_하진`(총 애니메이터 상태/볼트/탄창/파티클 수) · `HumanoidProbe.Particles 프리팹`
- 모델 검증: `L4D.EditorTools.ModelSnapshot.Capture 경로.png[,루트이름]` — 열린 씬에서 스킨드 메시가 가장 많은 루트(또는 지정 루트)를 2x2(정면/뒤/머리/측면)로 렌더 (+Z 정면 가정, 다른 물체는 촬영 중 `forceRenderingOff`, 중립 앰비언트·오클루전 컬링 끔). `CaptureScene 씬경로,png` 는 씬을 추가로 열어 찍고 닫는다, `CapturePrefab 프리팹,png` 는 빈 씬에 놓고 찍는다. 휴머노이드면 머리·발 본으로 구도
- 머티리얼 변환: `L4D.EditorTools.MaterialToURP.Convert "폴더;폴더|.mat|.asset"`(비우면 외부 모델 폴더 전부) / 메뉴 `L4DLike/Convert Model Materials to URP (Model Folders)`, 프로젝트 창 우클릭 `L4DLike/Convert Materials to URP`. URP 셰이더는 건너뛰므로 다시 돌려도 안전. .asset 안의 하위 머티리얼도 대상. 머티리얼(GUID·하위 에셋 ID) 을 유지한 채 `CopySerialized` 로 덮어써 원래 셰이더 속성을 정리한다
  - Poiyomi: 블렌드 값으로 불투명/컷아웃/반투명/곱/가산, 색 보정·별도 알파 마스크·Mochie 금속 맵(R 금속/G 스무스니스 → URP R/A)은 `URP_Baked/` 에 굽기. 스텐실 전용(앞머리 너머 눈)은 투명, 데칼(조준경)은 언릿 근사
  - lilToon: 셰이더 파일이 없어도 됨 — 머티리얼 YAML 의 셰이더 GUID 로 변형(lts/lts_o=불투명, cutout, trans…, `LilShaders` 표) 판별, 저장 안 된 속성은 lilToon 기본값(`_UseBumpMap` 0, `_UseReflection` 0 …). 반사 켜짐이면 금속 = `_Metallic`×금속맵.r, 스무스니스 = `_Smoothness`×스무스니스맵.r (이름에 rough 가 있으면 반전, 스무스니스맵이 없고 반사 색 맵이 Roughness 면 그것), 꺼짐이면 무광(0.2). 발광 = 색×색 알파×`_EmissionBlend`. HSVG 색 보정·알파 마스크는 굽기
  - 빌트인 Standard/Particles Standard/Legacy: URP `MaterialUpgraderRegistry` 업그레이더(리플렉션) / 레거시·모바일 파티클(Additive 등): URP Particles/Unlit (레거시는 `_TintColor`×2)
  - 원본은 `AssetBackups/MaterialToURP_<시각>/`, 결과 목록은 `Temp/MaterialToURP_report.txt`. 재현 못 하는 것: 툰/SDF 음영, 림, 아웃라인, 매트캡, 그랩패스 굴절, lilToon 레이어 텍스처·그라데이션
- 외부 에셋 진단/정리: `MaterialAudit.Report "대상;…"`(의존 머티리얼을 셰이더별로, URP 아님 목록 → `Temp/MaterialAudit.txt`) · `MaterialAudit.MissingSlots`(FBX 의 끊긴 머티리얼 연결 + 빈/분홍 슬롯) · `MaterialAudit.Remap 모델,머티리얼이름,대상.mat` · `MaterialAudit.ParticleMeshes` · `MissingScriptCleaner.Clean "폴더;…"`(프리팹 → 씬 순서로 없는 스크립트 컴포넌트 제거) · `AssetFixups.AnimatorParameters`(조건에 쓰였는데 없는 파라미터를 조건 종류로 추가) · `AssetFixups.ParticleMeshes`(서브메시 여러 개인 파티클 메시 → 합친 사본 `*_ParticleMesh.asset`) · `AssetFixups.RemoveNested 바깥,중첩`
- VRChat 에셋을 새로 넣으면: Report/MissingSlots 로 진단 → MaterialToURP → MissingScriptCleaner → AssetFixups → 콘솔 확인 → `ModelSnapshot.CapturePrefab 프리팹,png` 로 확인
- 메뉴/설정: `MenuOpen` · `MenuClose` · `MenuSettings sound|controls` · `Volume master|sfx|amb|music,0~1` · `Settings`(볼륨·감도·전체 키) · `Rebind n`(키 설정 n번째를 입력 대기로) · `KeyDown 키`/`KeyUp`(가상 키보드 이벤트로 리바인딩 시험) · `ResetSettings` — **테스트로 바꾼 설정은 PlayerPrefs 에 남으니 끝나면 `ResetSettings`**. 에디터 Game 창에 포커스가 없으면 가상 키 이벤트가 게임 액션(점프 등)에는 전달되지 않는다(리바인딩 캡처는 됨)
- 오디오: `GunshotTest 무기[,거리;거리…][,ground]` → `GunshotStatus`(총성(가까운 + 먼 층, 음속 지연 포함)을 거리마다 하나씩 재생해 리스너 출력 피크·층별 곡선 값·바닥 소음 — 음악·환경음은 측정 동안 0, 기본 = 위 25° 로 차폐 없이 / ground = 수평으로 레벨 차폐 포함, 무기 = pistol|smg|rifle|shotgun|hunting|vector) · `Audio`(실제 출력 RMS/피크 + 음악 레이어 볼륨·출력(out) + 재생 중 보이스와 거리·로우패스) · `AudioLog`(마지막 호출 이후 재생된 효과음 `시각:id`, 지연 재생은 `+초`) · `Sound 필드명`(예: `zombieAlert`, `voiceLow.help`) · `Stinger 필드명`(예: `stingerHorde`)
- 사운드는 귀로 확인할 수 없으므로 `AudioLog`로 이벤트 순서/타이밍을, `Audio`로 레이어·차폐를 검증하고, 파형은 파이썬(numpy/matplotlib 설치됨)으로 피크·루프 이음새·스펙트로그램을 본다.

**주의**
- 브릿지 `console.log` 가 비어 있으면 Unity 로그는 프로젝트의 `Logs/Editor.log` 에 있다 (빌드 결과 `route:`/`해시 OK` 확인용)
- `runInBackground`가 꺼져 있으면 포커스가 없을 때 플레이가 멈춘다(`Setup Project`가 켬).
- 스크립트 수정 후에는 반드시 `sync.sh`를 먼저 돌린다. 플레이 중에 핫 리로드되면 비직렬화 필드(`MaterialPropertyBlock`, 배열 등)가 null이 된다.
- 가상 입력이 켜지면(`SimActive`) 실제 키보드·마우스는 무시된다. 테스트 후 `DevTools.Clear`.
- `shot` 경로는 Windows 형식(`A:/...`)이어야 한다. `/a/...`는 저장이 실패한다.
- 브릿지 `shot`(ScreenCapture)과 `WaitForEndOfFrame` 은 **Game 창이 그려질 때만** 동작한다(사용자가 다른 Unity 탭을 보고 있으면 저장 안 됨/코루틴 멈춤). 플레이 중엔 `invoke L4D.DevTools.Shot 경로.png`(`DevTrace.RenderShot`: 메인 카메라를 `RenderPipeline.SubmitRenderRequest` 로 렌더 텍스처에 그림, UI 제외)를 쓴다 — `Trace` 의 스크린샷도 이 방식. `TimeInfo` = 프레임·시각·timeScale(멈춤 확인)
- 플레이 시작 직후 첫 배치에서는 `Press SlotN`이 누락될 수 있다. 무기 전환은 따로 보내고 `Report`로 확인한다.
- Unity를 재시작하면 `Temp/`가 비워진다. 브릿지는 로드 시 다시 생성되지만 백그라운드 테스트 명령은 먼저 중지할 것.
- PowerShell 5.1은 BOM 없는 UTF-8을 ANSI로 읽는다. `.ps1`은 ASCII로 작성한다. Bash heredoc 안에 긴 Python을 넣으면 파싱이 깨질 수 있으니 파일로 저장해 실행한다.
- 기존 에셋에 없는 새 필드의 **초기값을 바꾸면** 에디터는 메모리의 옛 값을 유지한다(도메인 리로드가 메모리 값을 다시 직렬화 — 2026-10-10 팔 스테미나 관성 0.5/1 → 0.7/2 가 플레이에 안 먹었다). `reimport <에셋>`(예: `Generated/Prefabs/Net/Survivor.prefab`)으로 디스크에서 다시 읽으면 새 초기값이 적용된다
- `UnityEngine.Object`에 `??`와 `?.`를 쓰지 않는다(파괴된 객체 판정 문제).
- 패키지를 추가하면 Unity 가 `Assembly-CSharp-Editor.csproj` 를 늦게 갱신한다 → `verify/gen.ps1` 은 런타임 참조를 에디터 프로젝트에도 (파일명 중복 제외) 넣는다. 패키지 변경 후 `gen.ps1` 다시 실행
- 독립 실행 플레이어 창은 포커스가 있으면 실제 키보드를 읽는다. 클라이언트 테스트 전에 `pb.sh "invoke L4D.DevTools.Move 0,0"` 으로 가상 입력을 켜 두면 실제 입력이 무시된다

## 9. 현재 상태 / 다음 할 일

**완료 (모두 플레이 검증):** 0 도구 · 1 TPS 이동/카메라 · 2 무기+드래그+이중 레티클 · 3 커먼 좀비 · 4 생존자 체력 규칙 · 5 AI 디렉터 · 6 봇 3명 · 7 특수 감염자 4종 · 8 캠페인 챕터 1 · 9 사운드 디자인(절차 합성 효과음·목소리·적응형 음악·차폐·잔향) · 10 캠페인 5챕터(챕터 진행/상태 이월, 질주·피날레) · 추가: 이동 시 스프레드 → 조준 보빙, 총-몸 각도 제한, 사망/다운 중 상호작용 차단, 끌면서 소생 · **11 온라인 4인 협동**(NGO 호스트 권한, 메뉴/접속/슬롯 인계·복귀, 모든 시스템 복제, 에디터 호스트 + 빌드 클라이언트 / 빌드 호스트 + 에디터 클라이언트로 검증: 이동·사격 피해·사망·다운/끌기 소생 양방향·헌터 제압/밀치기 구출·무기 줍기/드롭·챕터 전환 이월·중간 참가·퇴장 봇 복귀·90초 부하 무오류) · 캐릭터 모델(ENO/Rastachka, 절차 애니+IK, GSR/TKB-19 총) · **근접무기 3종(2026-10-04 구현·빌드 완료, 플레이 검증은 사용자 진행 중)** · **오픈 미션 "외곽 농촌 지대"(2026-10-05: 목표 3종·둥지·헬기 탈출 전 과정을 호스트로, 클라이언트 홀드 목표·방어 진행 표시·헬기 도착·미션 완료 화면을 에디터 호스트 + 빌드 클라이언트로 검증)** · 내리막 공중 판정 수정 · **좀비 부위 타격/파괴 + 생성 애니메이션(2026-10-05: 실제 사격으로 다리 절단, 절뚝/기어오기/박치기, 에디터 호스트 + 빌드 클라이언트에서 절단 표시·클라이언트 샷건 부위 판정 검증)** · 봇 총-몸 각도 제한 · 가리는 캐릭터 디더 반투명(셰이더 그래프) · **이동 클립 팩 비교 → Kevin Iglesias 8방향 적용(2026-10-07: 7세트 비교 페이지, 기본 세트 교체, 8방향 블렌드·세트별 보정, 실시간 미끄러짐 측정과 조준 8방향·스프린트·점프 촬영)** · **생존자 클립 애니메이션 + 무기별 팔 클립(2026-10-06: 이동·조준 옆걸음·뒷걸음·앉기·스프린트 측면 촬영, 무기 8종 손 클로즈업, 재장전 왼손 경로 수치 확인, 파쿠르·다운 전환, Rastachka 봇, 빌드 클라이언트에서 호스트의 이동 클립·재장전 팔 재현 검증)** · **GPU 인스턴싱(2026-10-07: GPU Resident Drawer + 오클루전 컬링, 개발 빌드 전후 측정·화면 비교)** · **미리 깔린 감염자 + 은신 경계도(2026-10-06: 오픈 미션 98마리·챕터 1 27마리, 세이프룸 0, 앉은 정면 접근 9m 감지 → 무리 경보)** · **상호작용 하이라이트 + 중앙 크로스헤어 제거(2026-10-06: 무기 테이블·아이템·정적 배칭 무전기, 주운 뒤 꺼짐)** · **뛰어들기·파쿠르·다운 동작 클립화(2026-10-07: 절차 자세를 머슬 클립 16개로 굽기 → 클립 재생, 각도·진행도별 절차/클립 비교 촬영과 뼈 위치 비교, 뛰어들기~일어서기 연속 촬영, 팔 클립 발 IK 버그·동작 중 발 지면 보정 버그 수정)** · **뛰어들기(2026-10-07: Space 두 번 → 날아서 배로 착지·미끄러짐·엎드려 사격·몸 돌리기·일어서기를 프레임 기록과 스크린샷으로, 빌드 클라이언트의 뛰어들기를 에디터 호스트에서 원격 표현으로 검증)** · **애니메이션 편집기(2026-10-07: 편집 씬 Scene 뷰 핸들 + 게임 화면 UI + 게임 씬 F9, 불러오기/저장/다른 이름/백업/팔 클립 재굽기)** · **인간형 적 — 적대/중립(2026-10-07: 테스트 야드에서 발견·교전·피해 측정·좀비와 교전·중립 경고 → 무리 적대·사망/무기 떨굼, 오픈 미션 약탈자 캠프/중립 무리 배치와 봇 교전, 에디터 호스트 + 빌드 클라이언트 복제)** · **파쿠르(2026-10-06: 테스트 야드 코스에서 제자리/스프린트 뛰어넘기 3종 연속·블록 올라서기·2.5m 턱 공중 붙잡기·슬라이딩으로 1.15m 틈 통과·슬라이딩 점프를 프레임 기록과 스크린샷으로, 빌드 클라이언트의 뛰어넘기를 에디터 호스트에서 원격 표현(종류·진행도·위치)으로 검증)**

**2026-10-07 추가 완료:** 어깨 너머 밀착 조준 카메라 · 조준경 1인칭 시점(헌팅 라이플) · 탄창 안 탄 블렌드 셰이프 표시 · 돌격소총 전술 재장전 + 장전 손잡이 당김(팔 클립 굽기) · 장전 소품(탄창·산탄을 손에 들고 재장전) · 인벤토리(방탄복 4·가방 3·벨트 2, 방어막·여분탄·벨트 능력, 줍기·맞바꾸기·이월·HUD) · 재장전 탄약 규칙(기본 탄창째 교체) · 다운 권총은 벨트 전용 · 낮은 틈 기어가기(뛰어들기 후 못 일어나던 버그) · 울타리 넘기 버그(장식 난간 콜라이더 + 파쿠르 감지 여러 높이) — 모두 플레이 검증, 인벤토리는 빌드 클라이언트 복제까지

**2026-10-08 추가 완료:** 방어막 자동 충전 제거(내려놓은 방탄복이 남은 방어막 기억) · 탄약량 = 예비탄 탄창 3개분·돌격소총 30발·권총 예비탄 유한 (처음엔 장탄수를 줄였다가 정정) · 공중 8방향 다이빙 클립(앞·뒤·옆 다이빙 촬영, 뒤로 다이빙 → 등을 댄 엎드림으로 이어짐) · 전술 재장전 Tac 클립 4종(탄입대 벨트 전용, 두 탄창을 함께 쥐는 동작을 클립으로 굽기 — 촬영·실시간 소리/탄약·빌드 클라이언트 원격 재현) · 권총 모델 GRAVE 18 REV(슬라이드 당김·사격 왕복·탄창 축 끼움·탄창 떨어짐)

**2026-10-10 추가 완료:** 감염자 스폰 구역 리워크(`SpawnZone` — 정해진 구역에서만 배회·미리 깔기·호드·특수·탱크, 종류별 색 기즈모, 전 씬 구역 배치·도달 검증, 생존자 시작·둥지·캠프 기즈모, CPU 지도에 구역 표시) · Scene 뷰 Gizmos 토글이 꺼져도 구역 표시(오버레이) · 오픈 미션 정찰대(좀비 2 · 약탈자 1 · 중립 1, 경로 순환/왕복, 교전·추적·처짐에 멈춤) · 성능 진단 도구(`Profile`·`RenderCensus`·`Perf` 끄기 실험, 스크립트 프로파일러 마커) — 에디터 Scene 뷰가 60fps 저하의 주원인, 빌드 100fps+ · 해 그림자 2단계 + 안개로 정한 시야 거리(빌드 메인 스레드 −1.1ms, 삼각형 −30%) · 권총 전술 재장전 오른손을 첫 키 그립으로 통일 + 편집기 `CopyKeyToAll`/`spread`/`diff` · 팔 스테미나(관성 정비례) + 저격소총 정지 고정·조준 소모·지침 · 조준경 PiP 렌즈(본 카메라 줌 최소, 렌즈 안만 확대) · **PVP 배틀로얄**(오픈 필드 4인 개인전 — 자기장 6단계·전리품·봇 PVP·미니맵·처치 피드, 에디터 호스트 + 빌드 클라이언트 검증) · 줍기 아이템이 클라이언트에서 안 사라지던 버그 수정 · 오픈 필드 지형 칠 저장 버그 수정

**2026-10-11 추가 완료:** **PVP 팀/개인 데스매치 + 맵 "화물 야적장"**(부활·점수·시간·줍기 재생성, 멀티 검증) · **PVP 로비**(방식·팀·준비·시작·결과, 경기 후 로비 복귀, 에디터 호스트 + 빌드 클라이언트로 데스매치·배틀로얄 왕복 검증) · 배틀로얄 맵 넓이 3배(바깥 고리 거점 8곳, 자기장 7단계) · 새 주무기 **벡터**(KRISS Vector, 소음기) · 돌격소총 기본 재장전 = 빈 탄창 떨구며 새 탄창 · 다이브 후 Space 로만 일어서기 · 엎드린 채 기어가기는 낮은 틈 밑에서만(평소엔 이동 키로 안 움직임) · **PVP 로비 최대 8명**(세션 정원·슬롯 8개 복제·2열 로비 화면·8줄 점수판·캐릭터 4명 추가) + **데스매치 봇 참가 켬/끔**(사람만 스폰·중간 참가 스폰·퇴장 디스폰·인원 조건) · **데스매치 맵 2·3 "폐허 도심 교차로"·"폐공장" + 로비 맵 선택·랜덤** · 지형/NavMesh 바이너리 gitattributes

**2026-10-12 추가:** 먼 총성(총마다 둔탁한 퍽 + 메아리 층, 음속 지연, 들리는 거리 90~140m → 90~650m) · 돌격소총·SMG 표시 이름 = 모델 이름(GSR·TKB-19) · TKB-19 장전 손잡이 당김(위 탄창 재장전 다시 만듦·전술 재장전에도·사격 왕복)

**2026-10-11 추가 (2):** 탄피 배출(총 6종 — 권총·소총·산탄 메시 파티클, 튕김·소리, 원격·인간형 적 포함)

**다음 후보 (미구현):** 나무 메시 합치기 + LOD(GPU Resident Drawer 위에 추가 최적화, 오픈 미션 나무 렌더러 1,551 → 517) · Unity Relay/Lobby(포트 포워딩 없이 인터넷 접속), 호스트 이전, 서버 측 사격 검증/지연 보상, 대역폭 최적화(좀비 NT 틱 조절) · 투척무기(파이프폭탄 삐삐음이 좀비를 끌어당김, 화염병, 담즙병) · Witch(울음소리 경고)/Charger/Jockey/Spitter · 난이도, 그래픽 옵션 · 좀비 풀링 · 실제 모델/애니메이션(+실제 녹음 사운드로 교체: `AudioFactory.Assign`의 클립만 바꾸면 됨) · 챕터 선택 메뉴 · 두 번째 캠페인 · (필요 시) Netcode 멀티

**수정 예정 버그 (보고됨, 아직 안 고침)**
- (없음 — 2026-10-02 보고된 "줍기 아이템이 클라이언트에서 사라지지 않음"은 2026-10-10 수정, 6장 "PVP 배틀로얄")

**알려진 한계:** (먼 총성) 지형·건물 사이 메아리를 실제로 계산하지 않고 소리에 구워 둔 메아리(어디서나 같은 결) · 먼 총성 방향은 직선 방향(산 너머로 돌아오는 소리 없음, 가리면 로우패스) · 소리를 늦게 듣는 건 먼 층만(가까운 층은 바로 — 75~100m 에선 크랙 뒤 쿵이 따라온다) · 실내·실외 구분 없음 · (탄피) 탄피는 각 피어 로컬 연출이라 피어마다 떨어진 자리가 다르다 · 계단·경사에서는 굴러 내려가지 않고 금방 멈춘다(감쇠) · 좀비·사람 몸(동적 콜라이더)엔 튕기지 않는다 · 근접무기·재장전 때 빠지는 탄은 없음 · 산탄은 펌프 때만(마지막 탄은 남은 채 재장전) · 바닥 재질별 소리 구분 없음 · (PVP 로비) 방 목록·검색 없음(직접 IP) · 채팅 없음 · 팀 크기는 정원의 절반씩 고정(봇을 끄면 사람 수는 달라도 됨) · 정원은 8 고정(호스트가 4·6 등으로 줄이는 설정 없음) · 슬롯 4~7 은 0~3 과 같은 모델(이름·색·목소리만 다름) · 봇을 켜면 8명이 다 스폰돼 생존자 4명일 때보다 무겁다(VRChat 아바타) · 팀 데스매치 점수 한도는 인원과 무관하게 25 · 배틀로얄은 봇 참가를 끌 수 없다 · (데스매치 맵) 맵은 빌더 코드라 손으로 고친 씬은 재빌드 때 돌아간다 · 맵마다 점수 한도·시간이 같다 · 폐공장은 실내라 어둡고 조명(점광원)이 많다 · 도심 사무실 계단(31°)이 가파른 편 · 메인 메뉴에서 바로 하는 개인전은 화물 야적장만(새 맵 개인전은 로비에서) · 경기 설정(점수·시간·자기장) 바꾸기 없음 · 경기 중 들어온 참가자는 그 경기에 바로 들어간다(로비 대기 없음) · 방식·팀은 호스트 정적 값이라 호스트가 게임을 끄면 초기화 · (PVP 데스매치) 맵 하나 · 부활 지점 점수는 단순(시야·거리) · 봇은 엄폐 없이 배회 지점과 적 쪽을 돈다 · 무기는 무작위 주무기 + 권총(로드아웃 선택 없음) · 처치 연속·어시스트 없음 · (벡터) 원본 에셋 폴더(`Assets/NanaHASHI_3D`)가 아직 커밋 안 됨 · 소음기 총성도 섬광은 그대로 · (PVP 배틀로얄) 최대 4명(슬롯 4개 — 빈자리는 봇) · 팀전·듀오 없음(개인전만) · 넓어진 맵에 4명이라 초반 교전이 드물다(자기장이 모음) · 낙하산·비행기 강하 없이 정해진 후보 지점에서 시작 · 전리품 배치는 빌드 때 고정(라운드마다 같은 자리) · 생존자 머리 판정은 캡슐 높이로 어림(머리 콜라이더 없음) · 다운·처형·부활 없음 · 자기장 벽은 단순 원통(땅 위 원 표시 없음, 미니맵에만 다음 원) · 봇은 엄폐·파쿠르·차량 없이 원 안을 돌며 보이는 적을 쏜다(사람보다 느린 반응·큰 오차) · 처치 피드의 무기는 막타 순간 처치자가 든 무기 · 관전은 살아 있는 첫 생존자부터(처치자 우선 아님) · 좀비 오디오·목소리 등은 협동 그대로 · 오픈 미션 씬은 다시 빌드해야 지형 칠이 보인다 · (팔 스테미나) 다른 플레이어 화면에는 보이지 않는다(소유자 로컬, 총구 각도만 복제) · 저격소총 정지 고정은 숨참기 소리·연출이 없다 · 지침 중에도 조준은 그대로 할 수 있다(흔들림·관성만) · 봇도 같은 규칙이라 목표를 자주 바꾸면 봇 관성이 커진다 · (정찰대) 경로는 빌더 표 고정(씬에서 지점을 옮겨도 되지만 재빌드하면 표대로) · 해산하면 다시 생기지 않음 · 좀비 정찰대는 생존자를 한 번 쫓으면 돌아오지 않는다(추적 포기 없음) · 사람 대열은 단순 한 줄(엄폐·산개 없음) · 정찰대끼리·캠프와 길이 겹쳐도 서로 비키지 않는다 · 중립 정찰대도 생존자를 보면 잠깐 멈춰 경계한다 · 캠페인 챕터엔 없음 · (스폰 구역) 구역은 빌더 표가 원본이라 씬 재빌드 때 손으로 옮긴 구역은 돌아간다 · 이벤트로 구역을 켜고 끄는 연결(예: 셔터가 열리면 그 너머 구역 켜기)은 아직 없다(닫힌 셔터 너머는 경로 검사로 걸러짐) · 탁 트인 오픈 미션은 숨은 지점이 적어(약 30%) 보이는 먼 자리에서도 나온다 · 봇의 따라잡기 순간이동은 스폰이 아니라 이동이라 구역과 무관 · (권총 GRAVE) 빈 탄창이어도 슬라이드가 뒤로 멈추지 않는다(LOCK 셰이프 미사용) · 왼손 장갑이 두꺼워 슬라이드를 잡을 때 손등이 높아 보인다 · 다른 색 머티리얼(G18R 1/2: 골드·실버 텍스처 변형)은 쓰지 않음 · (TKB-19 장전 손잡이) 던지는 탄창은 손에서 놓으면 그냥 아래로 떨어진다(던지는 속도 없음) · 손잡이 날개를 잡는 손 모양·자리는 생성값(애니메이션 편집기로 다듬기) · 볼트(`Bone.002`)는 몸통 안이라 거의 보이지 않는다 · (전술 재장전) 두 탄창은 좌우로 나란히 붙여 쥐는 한 가지 방식 · 권총 전술 재장전도 기본처럼 슬라이드를 당긴다 · (조준경) 시야가 총을 따라가므로 드래그가 큰 무기는 시야도 늦게 따라온다(의도) · 조준경 안에서 가까운 팀원은 그대로 가린다 · 조준경 진입/이탈 중 잠깐 내 머리 안이 보일 수 있다(빠른 디더로 지움) · 흔들림(탱크 펀치 등)은 조준경 시야에 안 들어간다 · (PiP 렌즈) 조준경 카메라를 한 번 더 그려 예전 방식보다 조준 중 약 1.2~1.5ms 무겁다(그림자 포함, 조준 안 할 때와는 비슷) · 머리 뼈를 접으므로 조준경 시점의 내 그림자에도 머리가 없다 · 눈이 렌즈 축에서 벗어날 때의 시차·사출동공 효과는 없다(렌즈 그림은 늘 가운데) · 조준경 몸통이 프리미티브 원통이라 테두리가 각져 보인다 · (어깨 너머) 오른쪽 벽에 붙으면 카메라가 머리 뒤로 당겨진다 · (탄 표시) GSR 탄창만 블렌드 셰이프가 있다(SMG·권총 등은 그대로), 30발 이상은 가득으로 · 인간형 적의 탄 수는 클라이언트 화면에선 가득 · (전술 재장전) 손잡이 잡는 손·주머니 위치는 생성값(애니메이션 편집기로 다듬기) · 다른 총은 예전 재장전(탄창 버리기) 그대로 · (인벤토리) 캐릭터 몸에 장비 모형이 보이지 않는다(HUD 만) · 가방은 효과 없음 · 장비를 바닥에 버리는 키가 없다(맞바꾸기만) · 봇은 장비를 줍지 않는다 · 인벤토리 전용 화면(Tab) 없음 · 방어막은 피해 종류와 무관하게 모두 흡수 · 방어막을 채우는 방법은 새 방탄복뿐(수리·탄약 더미 충전 없음) · (공중 8방향) 뒤로 다이빙은 다리를 편 채 등으로 날아간다(무릎을 굽히려면 애니메이션 편집기로 클립을 다듬기) · 공중 자세는 조준을 돌리면 공중에서도 구른다 · (인간형 적) 엄폐물을 찾아가지 않고(옆걸음·거리 유지만), 앉기·수류탄·파쿠르 없음 · 특수 감염자(헌터·탱크 등)는 인간형 적을 노리지 않는다 · 약탈자 ↔ 중립은 서로 싸우지 않는다 · 중립은 거점을 지킬 뿐 생존자를 따라오거나 돕지 않는다(근처 좀비를 쏘는 정도) · 조준을 겨누는 중립을 알려 주는 HUD 표시 없음(힌트 영역뿐) · 대사 없음(생존자 합성 신음 재사용) · 봇이 강해 봇 3명이면 약탈자 4명을 금방 정리한다 · 캠페인 챕터엔 아직 배치 안 함 · (미리 깔린 감염자) 특수 감염자는 경계도 없이 기존 규칙 · 경계도를 보여 주는 HUD 는 없음(좀비가 멈춰 돌아보는 것만) · 한 번 추적하면 포기하지 않음 · 봇은 리더가 앉을 때만 은신 · 오픈 미션 100마리 안팎의 프레임 비용은 따로 재지 않음 · (하이라이트) 외곽선은 메시를 부풀린 방식이라 오목한 모델·얇은 판은 테두리가 고르지 않다 · 벽 너머로는 보이지 않음(근처 물건은 카메라에서 보일 때만) · 부품이 많은 총은 겹친 면만큼 글로우가 진해진다 · (생존자 클립) 앉기는 Kevin 에 없어 Quaternius 클립이라 동작 결이 조금 다르다 · 스프린트는 앞 클립만(스프린트 중엔 몸이 이동 방향을 보므로 대개 문제없음) · 뒷걸음 달리기는 디딘 발 미끄러짐 0.5 m/s 로 다른 방향(0.2)보다 크다 · 비교 후보로 Quaternius 등을 고르면(F8) 옛 방식(앞 클립 + 다리 비틀기·거꾸로 재생) · 앉아 걷기 클립이 느려(0.79 m/s) 앉기 속도 2.2 에선 ~2.8배속 · 점프 시작/착지 클립 미사용(공중 = 점프 루프) · 아이템·소생은 절차 자세 그대로(뛰어들기·파쿠르·다운·사망·제압은 구운 동작 클립 — 손으로 다듬기 전엔 절차 자세와 같은 모습) · 제자리 회전은 걸음 클립을 천천히 돌릴 뿐 · 팔 클립은 하진(ENO) 기준으로 굽혀 Rastachka 는 팔이 짧아 손이 ~4cm 못 닿을 수 있음 · 탄창 삽입구/주머니 위치는 추정값(총마다 실제 탄창 위치와 다를 수 있음) · 근접 휘두르기 모션은 무기 위치 절차(손은 따라감) · (뛰어들기) 봇은 뛰어들지 않는다 · 일어서기는 Space 만(스프린트·앉기로는 안 일어남) · 엎드린 채 위치를 옮길 수 없다(낮은 틈 밑만 기어감 — 엎드려 조준만 돌림) · 일어서기는 중간에 취소 못 함 · 무적 시간 없음(피하는 건 위치 이동뿐), 엎드려도 좀비는 그대로 때린다 · (파쿠르) 봇은 파쿠르를 하지 않고 NavMesh 로 돌아간다 · 좀비도 뛰어넘기/오르기 링크가 없어 장애물을 돌아온다(턱 위로 올라가면 2.1m 아래에서 손을 뻗어 때림) · 경로 이동 중엔 캐릭터 컨트롤러가 꺼져 좀비/팀원을 통과한다 · 낮은 틈을 빠져나오는 순간 카메라가 천장에 눌려 잠깐 캐릭터에 붙는다 · 올라서기 경로가 벽 모서리를 몇 cm 파고들 수 있다(시각만) · 원격 피어의 자세 진행도는 보간 지연을 0.1초로 가정 · 파쿠르 기합 목소리는 없다(짚기/마찰 효과음만) · (오픈 미션) 봇은 목표를 스스로 하지 않고 따라다니며 싸운다 · 거점 보급품도 위 "줍기 아이템이 클라이언트에서 사라지지 않음" 버그의 영향을 받는다 · 화면 밖 마커 여러 개가 같은 가장자리에 몰리면 옆으로만 비킨다 · 나무/바위는 프리미티브라 렌더러가 많다(정적 배칭) · 지형 위 집/울타리는 거점 평지 밖에서 약간 뜨거나 묻힐 수 있음 · (좀비 부위 파괴) 팔다리는 어깨/엉덩이 단위로만 떨어진다(아래팔만 잘리지 않음) · 각 피어의 애니메이션 위상이 조금씩 달라 휘두르는 팔다리 판정이 피어마다 미세하게 다름(클라이언트 판정 신뢰) · 잘린 조각은 각 피어 로컬 물리 · 특수 감염자는 부위 파괴 없음 · (캐릭터 모델) 목소리는 기존 남녀 설정 그대로(하진·도윤·카터 Low = 남성 톤인데 모델은 여성) · Rastachka 는 렌더러 75개라 무겁다 · 머리카락/옷 흔들림(PhysBone) 없음 · 총 쥔 손 모양은 무기 팔 클립의 생성값(Animation 창에서 다듬을 수 있음) · 바운드가 부풀려진 총 스킨드 메시 때문에 ModelSnapshot 으로 총만 찍으면 화면이 빔 · (네트워크) 클라이언트 사격 판정 신뢰(치트 방지 없음) · 직접 IP 접속만(외부는 UDP 포트 포워딩) · 호스트가 나가면 세션 종료 · 클라이언트에서 피격 RPC 가 체력 NV 보다 먼저 오면 다운되는 순간 신음이 한 번 더 날 수 있음 · DevTools 상태 명령은 호스트 전용 · (기존) 봇이 가장 가까운 무기(대개 SMG)를 골라 무기 구성이 겹침 · 봇 전투력이 강한 편 · 총 보빙 주기는 걸음 클립 위상과 독립적(발소리는 클립 착지에 맞춤) · 좀비는 벽 타기/낙하 링크 없음 · 그림자 포인트 라이트가 많아 섀도 아틀라스 경고 로그 · **플레이어가 죽으면 봇은 목표(세이프룸/버튼/스위치/탑승)를 스스로 진행하지 못하고 버틴다**(전멸하거나 재시작) · 질주 이벤트는 가만히 있으면 순식간에 압도됨(달려야 함) · 합성 목소리는 모음 위주라 말(대사)은 없음 · AudioMixer 없이 코드로 믹스(사용자 볼륨은 `GameSettings` 배율, 내부 밸런스는 `MusicDirector`/`SoundDef.volume`) · 표면 재질별 발소리/착탄 구분 없음(콘크리트 하나)
