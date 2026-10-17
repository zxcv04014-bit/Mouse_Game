# 과자통 구출 작전 본부

### 2026-10-17 원본 1Hand Up Attack A 1/2/3 연결 (현재 사용)

- 기본 팔 몸통 겹침 후속: 역방향으로 돌아간 상완 자세를 기존 중립 팔 자세에서 다시 배치했습니다. 상완을 몸 바깥 방향으로 벌려 팔꿈치/손이 옆으로 나오도록 하고, 그 팔에 맞춰 carry 소켓만 다시 배치했습니다. 게임 내 팔꿈치와 손의 캐릭터 기준 x 약 .37/.43m. 앞·옆 화면 및 RestoreCombatPose 후 실제 LateUpdate 재적용 화면 `OutsideCarryRuntimeFront.png`, `CarryArmOutsideSide.png` 확인. 공격 3타/기본 부착 소켓은 그대로입니다. 표면 Raycast 검사는 유효한 몸통 hit가 없어 수치상 관통 통과 판정의 근거로 쓰지 않았습니다.

- 검끝 아래 기본 잡기: 기본 팔을 몸 옆으로 낮추고, carry 전용 무기 소켓 자세를 분리해 손잡이 앵커를 유지하면서 검끝이 앞/아래로 향하도록 했습니다. `Use Carry Sword Socket Pose`, `Carry Sword Socket Euler/Position`에서 조절합니다. 기존 실제 소켓 부착값과 공격 클립은 변경하지 않으며 Update에서 소켓 원래 값을 복원하므로 원본 공격 중에는 carry 잡기 방향을 적용하지 않습니다. Game View `SwordTipDownSideFinal.png` 확인.

- 기본 검 자세 후속 변경: 검 팔의 상완을 몸 옆으로 좁히고 팔꿈치 굽힘을 줄여 손을 낮췄습니다. `authoredSwordUpperEuler` / `authoredSwordForearmEuler`만 변경했으며 손목·무기 소켓·원본 3타 연결은 그대로입니다. 실제 호스트 정지 자세의 앞/옆 Game View `RelaxedSwordCarryFront.png`, `RelaxedSwordCarrySide.png` 확인 후 프리팹에 저장했습니다. Inspector `Equipped sword carry`에서 조정할 수 있습니다.

- 요청에 따라 자세 보정 없이 원본 Generic FBX를 기본 HumanPose 뼈 구조 변환만 하여 `MouseRaw1HandUpAttack1/2/3.anim`으로 연결했습니다. 원본 FBX는 변경하지 않았습니다. 원본 길이 2.4/2.6/2.0초, 재생 속도 1. 루트 이동은 기존 플레이어 이동 코드가 담당하는 in-place 재생입니다.
- `ConnectOriginalMouseAttacks`는 기존 Setup/직접 자세 키/타이밍 리맵/IK/근육 값 제한/머리 회피/팔 궤적 생성 경로를 호출하지 않습니다. 공격 레이어는 전신 Override이며 별도 Full Body 중첩 레이어는 런타임 비활성입니다. 3연격 다음 입력 연결은 각 클립 90% 지점입니다.
- Inspector `Use Unmodified Sword Attacks`에서 공격 중 절차적 팔/손목/몸통/머리/방패 회피 overlay를 우회합니다. 발 보정 컴포넌트도 비활성화했고 손가락 강제 grip도 공격 중 생략합니다. 대기 검 자세와 기존 방어 기능은 별도로 유지합니다.
- 실제 호스트에서 1타→2타 입력 전환 및 3타 직접 시작을 확인했습니다. Game View `Original1HandAttack1Connected.png`, `Original1HandAttack2Connected.png`, `OriginalAttack3Verified.png`. 3타 clip 이름/phase도 확인했습니다. 모션의 관통/과장 등은 원본 변환 결과를 비교하도록 그대로 두었으며 자연스러움 보정은 하지 않았습니다. Play 종료, 씬 미저장.

### 2026-10-17 1타 직접 자세 키로 교체 (현재 활성 경로)

- 기본 검 들기 후속 수정: 공격 Ready 자세를 프리팹 carry에 자동 복사하는 코드를 제거했습니다. 기본 들기는 별도로 저장하며 공격 Rebuild 후 값이 유지되는 것을 확인했습니다. Idle 기반 상완 방향, 앞쪽으로 굽힌 팔꿈치, 중립 손목을 게임 내에서 직접 배치했습니다. `NetworkMouse` Inspector > Equipped sword carry > Authored Sword Upper/Forearm/Hand Euler에서 편집합니다. 공격 중간 키는 이번 기본 들기 수정에서 변경하지 않았습니다. 실제 호스트 정지 상태 앞/옆 화면: `Captures/HoldNeutralGripFrontLive.png`, `HoldNeutralGripSideLive.png`. 씬/카메라는 저장하지 않고 Play 종료했습니다.

- 후속 팔 뒤틀림 수정: 초기 자세 배치에서 검 방향을 강제한 결과 준비 키의 팔뚝 축이 거의 반 바퀴 뒤집혀 있었습니다. `repose_authored_sword_arm.cs`로 4개 중간 키를 Ready 기준 동일 팔꿈치 방향으로 다시 배치하고 손목 로컬 회전을 유지했습니다. 실행 시 보정 추가가 아닌 에셋 키 교체입니다. 팔뚝 Ready 대비 최대 변화 33.93도, 손목 변화 0도, 60Hz 관절 최대 변화 5.3도. 실제 호스트 Game View `ArmReposeLoadLive/PassLive/FinishLive.png` 확인. 검 중심선 몸 표면 교차 0/121. 팔 뒤틀림 수정이며 타격감 완성 판정은 아닙니다.

- `Use Authored First Strike`가 켜져 있으면 기존 리타기팅/궤적 보정 빌드 전체를 우회합니다. `MouseAuthoredSwordAttack.asset`의 6개 자세와 시간으로 1타 클립을 직접 작성합니다. 기존 2/3타는 이번 변경 대상이 아닙니다.
- 초기 자세 데이터만 기존 몸통/하체에서 복사하고 팔을 한 번 배치했습니다. 이후 빌드와 공격 재생에서는 해당 자세의 로컬 회전 키를 보간하며, 이전 손목/궤적 IK를 다시 누적하지 않습니다. 검 대기 오른팔도 Ready 자세를 사용합니다.
- Inspector에서 `Bone Names`에 대응하는 각 Pose의 `Local Euler`, `Pelvis Position`, `Time`을 수정하고 에셋 컨텍스트 메뉴 `Build first attack from these poses`로 반영합니다. Ready와 Ready recovery는 함께 수정해야 합니다.
- 로컬 호스트에서 실제 장비 장착 및 공격을 실행하고 Game View의 준비/베기/마무리를 확인했습니다. `Captures/AuthoredReadyLive.png`, `AuthoredLoadLive.png`, `AuthoredPassLive.png`, `AuthoredFinishLive.png`. 테스트 카메라는 Play 중에만 변경했으며 종료 후 씬은 저장하지 않았습니다.
- 검사: 검 중심선-전체 몸 표면 교차 0/121, Idle 시점 변경에 따른 공격 관절 차이 0, 60Hz 환산 관절 최대 변화 15.5도. 발 최대 이동 약 10.3cm로 디딤 동작은 남아 있습니다. 이 수치들이 연출의 자연스러움을 보장하는 것은 아닙니다.
- 보조 앞/옆 Animator 미리보기: Git 제외 `Captures/AuthoredFirstReview.gif`.

### 2026-10-17 공격 중 Idle 유입과 손목/팔뚝 뒤틀림 수정

- 원인 확인: 기존 full-body 공격에 모델 루트의 위치/회전 및 왼팔 채널이 빠져 있어 Override 가중치 1에서도 Idle이 그 부분에 적용됐습니다. Idle 루트에는 실제 이동/회전 변화가 있었으며 왼팔도 별도로 움직였습니다.
- full-body 클립의 미작성 Idle 채널을 Idle 0프레임의 상수 값으로 채웠습니다. 상체 공격에도 왼팔을 기록하고 마스크에 포함해 방패 팔의 Idle 움직임을 차단했습니다. 이동 중 하체는 기존 locomotion을 유지합니다. Empty 상태의 Idle 클립은 진입 시 루트 오프셋 유지를 위해 남깁니다.
- 손목 편향은 40도, 팔뚝 축 회전은 중립 기준 ±75도로 제한했습니다. 회전 각도의 ±180도 경계에서 긴 경로로 돌아가지 않게 하고, 팔꿈치 평면을 검 방향에 맞춰 손목만으로 검을 돌리지 않도록 했습니다. 3타는 팔을 낮게 뻗은 상태로 수직 방향을 강제하던 자세 대신 큰 대각 내려베기로 조정했습니다.
- `Maximum Combat Wrist Bend`, `Maximum Combat Forearm Roll`, `Combat Elbow Grip Alignment`에서 조절 후 Rebuild합니다.
- 검증: underlying Idle 시점을 0/.3/.7로 바꿔도 같은 공격 시점의 루트/상체/양팔 차이는 0도/0m (`test_attack_idle_isolation.cs`). 구운 클립에서 손목 중립 대비 최대 40.1도. 실제 검 호는 약 139.1/148.1/141.1도, 역방향 이동은 2.8/.2/0도. 단발/연격/이동 중심선-머리 교차 및 소켓 드리프트 0. 관절 급변/발 검사 통과. 실제 호스트 Play 입력 검증은 이번 수정에서 하지 않았습니다.
- 앞·옆 및 손목 확대 렌더를 확인했습니다. Git 제외 `Captures/StableGripSwordCombo.gif`, `StableGripCloseup.png`.

### 2026-10-17 흔들기 대신 방향성 있는 베기

- `Use Directional Cuts`를 켜서 손/검/골반/가슴의 타격 궤적을 직접 구성했습니다. 이번 모드는 원본 팔 자세를 그대로 재생하는 모드가 아닙니다. Universal Library의 타격/복귀 구간과 발 디딤, 기존 빠른 타이밍을 사용하며 상체와 검 궤적을 쥐에 맞게 별도로 구웠습니다.
- 1타 대각 베기 → 2타 반대 방향 베기 → 3타 내려베기. 타격 중에는 준비 방향에서 마무리 방향까지 큰 호로 진행하고, 복귀는 검을 낮추는 다른 경로를 사용합니다. 손 위치는 곡선으로 전방을 지나가며 골반이 먼저 회전합니다. 세로 가드와 손가락 잡는 자세를 유지합니다.
- Inspector: `Directional Cut Seconds`, 타격별 `Cut Load/Pass/Finish Hands` (어깨 기준 미터), `Cut Load/Finish Blades` (캐릭터 방향), `Cut Load/Finish Hip/Chest Yaw`. 손의 Pass는 곡선 제어점입니다. 에셋 메뉴 Rebuild로 반영하며 1/2타 연격 시점도 Cut Seconds에 맞춰 계산합니다.
- 구운 실제 검 방향 검사: 1/2/3타 회전 약 143.7/164.8/145.6도. 베기 구간의 되돌림은 10.1/0/0도이며 1타의 작은 되돌림은 준비 자세 정착 구간에 남습니다. 검사가 자연스러운 연출 전체를 보장하는 것은 아니며 앞·옆 렌더도 함께 확인했습니다.
- 단발/연격/이동의 검 중심선-머리 교차 및 소켓 드리프트 0, 대기 복귀 확인. 관절 변화 최대 23.7/21.7/20.3도(60Hz 환산), 발 회전 최대 6도 검사 통과. 이번 방향성 베기 변경은 실제 호스트 Play 입력 검증 없이 Animator Preview로 확인했습니다.
- 최종 미리보기: Git 제외 `Captures/DirectionalSwordCombo.gif`와 `DirectionalSwordFront/Side.png`.

### 2026-10-17 원본 기반 팔 궤적과 자세 정리

- `Fit Universal Reach`로 원본 손 궤적을 어깨 기준의 도달 가능한 앞쪽 공간에 연속적으로 맞춥니다. 팔꿈치와 팔뚝 회전을 함께 풀어 손목만 꺾이지 않도록 합니다. 이전의 고정 팔 벌림/큰 머리 회피 구체 보정은 이 모드에서 사용하지 않습니다.
- 프리팹의 `Prevent Attack Head Overlap`을 껐습니다. 새로 구운 클립과 전환만으로 머리 관통 검사를 통과했으며, 런타임에 손을 정해진 위치로 끌어내리지 않습니다.
- 몸통 회전 폭과 손목 회전 속도를 줄이고 3타의 복귀를 일찍 시작했습니다. 발 회전은 최대 약 10도로 제한합니다. 빠른 타격 타이밍(.95/1.05/1.30초), 세로 가드와 기존 손가락 잡는 자세는 유지합니다.
- Inspector: `MouseSwordAttackTuning.asset`의 `Fit Universal Reach`, `Universal Reach Min/Max` (어깨 기준 캐릭터 방향, 미터), `Universal Blade Forward`, `Maximum Combat Wrist Bend`, `Combat Joint/Forearm Turn Speed`, 상체/복귀 항목. 변경 후 에셋 메뉴 Rebuild. 재설치 메뉴도 현재 자세 프리셋으로 갱신했습니다.
- 최종 검증: 단발 78프레임, 연격/이동 각 146프레임에서 머리 중심선 교차·소켓 드리프트 0, 대기 복귀 확인. 구운 클립 관절 변화 최대 18.8/18.5/19.0도(60Hz), 발 디딤/회전 검사 통과. 로컬 호스트에서 공격 레이어 활성화를 160프레임 관찰했지만 당시 Grounded=false/walking=true였고 게임 카메라가 가려져 정지 자세의 플레이 시각 검증으로는 사용하지 않았습니다. 앞·옆 PreviewRenderUtility 렌더로 자세를 비교했습니다.
- Git 제외 미리보기: `Captures/NaturalSwordCombo.gif`; `NaturalSwordComparison.gif`는 왼쪽 수정 전/오른쪽 수정 후입니다. Play 테스트는 종료했고 씬은 저장하지 않았습니다.

### 2026-10-17 빠른 검 타격 타이밍

- 구운 클립 길이를 .95/1.05/1.30초로 줄이고, `Attack Timing` 곡선으로 준비 뒤 타격 구간을 빠르게 통과하도록 조정했습니다. 3연격은 약 2.1초입니다 (기존 약 3초). 세로로 돌린 가드/손잡이 위치는 유지합니다.
- `SetupMouseSwordCombo`가 타이밍 곡선에 맞춰 `Combo Link Points`도 다시 계산합니다. 에셋의 `Retime Attacks`, `Attack Clip Seconds`, `Attack Timing`으로 수정 후 Rebuild하면 됩니다.
- 검 여유 공간이 머리 기울기를 따르며 공격에서 걷기로 돌아가는 구간에도 유지됩니다. 현재 프리팹 `Sword Head Radius`는 .5m입니다.
- 재현용 도구 본문: `apply_swift_sword_timing.cs`. 최종 미리보기: Git 제외 `Captures/SwiftSwordCombo.gif`.
- 검증: 단발 78프레임/연격·이동 각 146프레임 검 중심선-머리 교차 및 소켓 드리프트 0; 대기 복귀 확인. 구운 클립의 관절 최대 변화 29.0/27.2/31.0도(60Hz 환산), 콘솔 오류 0. 실제 게임 입력/멀티 플레이는 이번 타이밍 조정에서 실행하지 않았습니다.

### 2026-10-17 Universal Animation Library 2 공격 교체

- `Assets/Animations/UniversalAnimationLibrary2/UAL2_Standard.fbx` 및 CC0 라이선스를 추가했습니다. RM 버전은 사용하지 않습니다.
- 기존 Animator의 Attack 1/2/3과 프리팹 연결을 유지하며 여섯 `MouseSwordAttack*.anim`의 내용을 새 원본 A/B/C로 교체했습니다. 기존 원본 `1Hand_Up_Attack_A_*.fbx`는 삭제하지 않았지만 현재 공격 생성 소스로 사용하지 않습니다.
- A/B에는 별도 `_Rec` 복귀 동작을 연결합니다. 완성 클립 길이는 1.40/1.57/2.00초이며, 연격 시 원본 공격이 끝나는 .433/.533초에 다음 공격으로 넘어갑니다. `NetworkMousePlayer`의 `Combo Link Points`가 클립별 링크 시점을 담당합니다.
- 이전 수작업 키포즈를 끄고 Humanoid 변환으로 원본 동작을 옮겼습니다. 팔 벌림, 머리 여유 공간, 복귀 자세, 발 디딤을 쥐 체형에 보정합니다. 공격 전환 중에는 실제 계산된 손·검 위치에 추가 보정을 적용합니다. 엄지/손가락 잡는 자세는 `MouseSwordGrip`을 유지합니다.
- 조절: `MouseSwordAttackTuning.asset`의 `Universal Arm Outward`, `Universal Head Center Offset/Radius`, 발 디딤 및 상체 항목. 에셋 메뉴의 `Apply settings and rebuild attack clips`로 다시 생성합니다. `NetworkMouse` 인스펙터에서는 공격 속도/클립별 링크 시점과 `Sword head clearance during Animator blends`를 조절합니다.
- 재현 메뉴: `Tools > Mouse > Apply Universal Library 2 Sword Combo` (권장 프리셋으로 재설정 후 생성하므로 사용자 튜닝값을 유지하려면 에셋의 Rebuild를 사용).
- 검증: 실제 Animator 평가에서 단발 106프레임, 연격/이동 각 200프레임의 검 중심선-머리 교차 0, 소켓 위치/회전 드리프트 0, 대기 상태 복귀 확인. 구운 클립의 관절 급변 및 발 디딤 검사 통과, 콘솔 오류 0. 실제 멀티 플레이 조작 검증은 이번 교체에서 수행하지 않았습니다.
- 미리보기: Git 제외 `Captures/UniversalSwordCombo.gif`와 `UniversalFinalFront/Side/Grip.png`.

### 2026-10-16 검 손잡이 밀착 보정

- `NetworkMouse` 프리팹의 오른손 소켓 위치를 미세 조정하고, `MouseSwordGrip`으로 무기 장착 중 손가락 10개 관절의 잡는 자세를 유지합니다. 엄지는 손잡이 쪽으로 감쌉니다.
- Inspector의 `Mouse Sword Grip`에서 `Hold Sword Grip`, `Grip Strength`, `Fingers`의 관절별 각도를 변경할 수 있습니다. 맨손에서는 적용하지 않고, Update/비활성화 때 원래 애니메이션 자세를 복원합니다.
- 이번 변경은 손가락/소켓만 대상으로 하며 공격 클립과 손목 궤적은 변경하지 않았습니다.
- Unity Animator 3연격 양면 확대 캡처: `Captures/GripAfterFront.png`, `GripAfterSide.png`; 전신: `GripFixedFullBody.png` (Git 제외).
- 검증: 단발/연격/이동 공격의 검 중심선-머리 교차 0회, 소켓 드리프트 0, 맨손 복원 오차 0, 콘솔 오류 0. 손잡이 접촉은 확대 렌더로 확인했으며 메시 전체 충돌을 수학적으로 보장하는 검사는 아닙니다.

## 실사용 환경 버전

- Unity 씬: `game_project_Mouse/Assets/Scenes/MouseLobby.unity`
- 환경 프리팹: `game_project_Mouse/Assets/Prefabs/Environment/MouseLobby.prefab`
- 모델/재질/공유 텍스처: `game_project_Mouse/Assets/Model/Environment/MouseLobby/`
- 편집 가능한 Blender 원본: `MouseLobby_Playable.blend`

Unity에서 MouseLobby 씬을 열고 Play → Host(Server + Client)로 기존 쥐를 조작합니다.
기존 MultiplayerTest 씬과 플레이어 프리팹은 변경하지 않았습니다. MouseLobby 씬은 Build Profiles의 Scene List에 추가했습니다. 빌드의 시작 씬 순서는 바꾸지 않았으므로 대기실부터 시작하려면 MouseLobby를 Scene List 맨 위에 놓습니다.

벽은 360도로 닫혀 있고 Unity 씬에는 둥근 금속 천장을 추가했습니다. 바닥·벽·천장·큰 가구에 충돌체가 있으며, 네트워크 입장 위치 3개와 기존 NetworkManager/HUD를 연결했습니다. 출구 끝의 임시 벽은 접속한 전원이 준비하면 사라집니다. 별도의 준비 UI 대신 인원수만큼 나타나는 1·2·3 발판 점등으로 상태를 표시하고, 출구 진입으로 네트워크 씬을 전환합니다.

Inspector 조절 위치:

- `MouseLobby` → Transform Scale: 방 크기(현재 1.5배). 크기를 바꿀 때 Player Spawn_0~2 위치도 같이 조정합니다.
- `Main Camera` → Player Free Camera: 각도, 거리, 따라가는 높이.
- `Main Camera` → Lobby Camera Obstruction: 벽/가구 카메라 충돌 여유.
- 프리팹 내부 LightMarker의 Light: 조명 색/강도/범위.
- 프리팹 내부 COLL_ 오브젝트의 Box Collider: 가구 충돌 범위(렌더러는 꺼져 있음).

### 천장과 카메라 시야

- Unity 씬의 `Cookie Tin Ceiling`은 고정된 금속 뚜껑입니다. 별도 프리팹은 `Assets/Prefabs/Environment/MouseLobbyCeiling.prefab`에 있습니다. 기존 Blender 파일에는 천장이 포함되지 않으며 Unity 에디터 생성 코드 `AddLobbyCeiling.cs`로 제작했습니다.
- 각 클라이언트의 카메라에서 천장이 로컬 쥐를 가리거나 천장 가까이 들어가면 부드럽게 숨깁니다. 시야가 확보되면 다시 나타납니다. 이 효과는 다른 플레이어에게 동기화하지 않습니다.
- `Cookie Tin Ceiling → Lobby Ceiling Visibility → Hidden Opacity`: 숨겼을 때 남길 투명도(기본 0, 완전히 숨김).
- `Fade Speed`: 나타나고 사라지는 속도. `Camera Clearance`: 천장 근처 카메라의 여유 거리. `Focus Offset`: 쥐를 바라보는 기준 높이.
- 천장 렌더링만 숨기며 Mesh Collider는 계속 켜져 있습니다. 카메라 충돌 보정은 천장 대신 이 숨김 효과를 사용하고, 벽·가구 충돌은 기존대로 처리합니다.
- 천장으로 기존 실내 조명이 암전되지 않도록 천장 그림자 투사는 꺼뒀습니다. 실내/외부 화면, 카메라 상부 시점 숨김, 내부 시점 복원 및 숨김 중 물리 충돌을 확인했습니다.

### 준비 발판과 출발

- 준비가 확정되기 전에는 올라가면 켜지고 내려오면 꺼집니다. 점프해서 높이 지나가거나 소품을 올리는 것은 준비로 세지 않습니다.
- 접속 인원이 1/2/3명이면 발판도 1/2/3개만 표시하고 활성화합니다. 현재 전원이 서로 다른 발판에 동시에 서면 준비가 확정됩니다. 이후 내려와도 불은 유지되고 출구가 열립니다. 접속·퇴장으로 인원이 바뀌면 준비를 취소합니다.
- 기본적으로 준비 완료 후 문이 충분히 열렸을 때 한 명이 문턱을 넘으면 전원이 함께 즉시 다음 씬으로 이동합니다. `Departure Delay`는 0초이며 감지 구간은 문턱부터 바깥쪽 1.5m입니다. 문 앞에서 멈춰 서 있을 필요가 없습니다.
- `Lobby Ready & Departure → Mouse Lobby Flow → Match Connected Players`는 기본 켜짐입니다. 혼자 테스트할 때도 변경할 필요가 없습니다. 끄면 `Required Players` 고정 인원 설정을 사용합니다.
- 준비 완료 시 출구 문이 사라지지 않고 왼쪽 경첩을 중심으로 바깥으로 열립니다. `Exit Door Motion → Door Open Angle` 기본 -105도, `Door Opening Seconds` 기본 1.2초입니다. `Door Hinge`를 지정하면 경첩 위치를 직접 바꿀 수 있습니다. 인원 변경으로 준비가 취소되면 다시 닫히며, 충분히 열리기 전에는 출발 판정을 보류합니다. 늦게 들어온 클라이언트에도 현재 열림 상태를 적용합니다.
- `test_exit_door.cs`로 닫힌 문 충돌, 열린 통로, 닫기 원위치 복귀를 검사합니다. 기존 문 메시와 충돌체를 그대로 사용합니다.
- `Game Scene`은 임시로 `Assets/Scenes/MultiplayerTest.unity`입니다. 본게임 씬이 만들어지면 Build Profiles에 등록하고 이 경로를 변경합니다.
- `Require Everyone At Exit`를 켜면 전원이 출구에 모여야 출발합니다. `Departure Delay`로 대기 시간을 바꿉니다.
- `test_immediate_departure.cs`로 로컬 호스트의 발판 준비, 문이 열리는 중 이동 차단, 문턱 직전 비출발, 문턱 통과 첫 업데이트에서 씬 전환 요청을 확인했습니다. 이후 `MultiplayerTest` 씬 도착 및 플레이어 생성도 확인했습니다.
- `Ready 1~3 → Lobby Ready Pad`에서 점등 색·강도·감지 반경을 바꿉니다.
- 서버 판정은 테스트 플레이어로 3인 조건을 재현해 확인했습니다. 실제 씬 전환과 호스트 유지도 확인했으며, 별도 PC 3인 연결 테스트는 추가로 필요합니다.

### 검·방패 장비 거치대

- 검을 든 상태에서 좌클릭을 이어 누르면 `1Hand_Up_Attack_A_1/2/3.fbx` 기반 3연격이 진행됩니다. 각 타격 중 다음 클릭은 하나만 예약합니다. 입력이 끊기면 복귀하고, 마지막 타격 후에는 짧은 회복 시간이 있습니다. 맨손 좌클릭은 기존 잡기 기능입니다. 방패 막기 또는 맨손 전환은 진행 중인 콤보를 취소합니다.
- 원본 공격 FBX를 임시 Humanoid 관절 기준으로 변환한 `MouseSwordAttack1~3.anim`(이동 중 상체)과 `MouseSwordAttack1~3_FullBody.anim`(정지 전신)을 사용합니다. `Sword Attack`/`Sword Attack Full Body` 레이어를 사용하며 걷기·달리기·점프 및 방어 레이어는 유지합니다. 공격 방패 팔은 원본 클립에서 제외해 기존 들고 있는 자세가 몸통을 따라가도록 했습니다.
- `NetworkMouse.prefab → Network Mouse Player → Sword three-hit combo`에서 공격 클립, `Sword Attack Speed`(기본 1.9), `Combo Queue Start`(입력 예약 시작 시점), `Combo Link Point`(다음 타격 연결 시점), `Combo Reset Window`, `Combo Finisher Recovery`, `Attack Blend Seconds`를 조정합니다. 시간 비율은 0~1입니다. `Use Full Body Attack When Stationary`가 켜져 있으면 지상 정지 중 발·골반을 쓰며, 이동/공중에서는 상체 공격으로 전환합니다.
- 공격 변환은 기존의 월드 회전 복사 대신 임시 Humanoid 아바타와 `HumanPoseHandler`로 인체 관절별 동작을 쥐 리그로 옮깁니다. 플레이어 자체는 기존 Generic 리그를 유지합니다. 원본 FBX는 수정하지 않습니다. 원본 근육 범위 밖의 동작을 제한하고 척추·목 회전을 나눠, 고개가 뒤로 돌아가는 자세를 줄였습니다.
- `Attack torso correction`의 `Attack Torso Motion`(기본 .85), `Attack Max Torso Lean`(24도), `Attack Max Torso Twist`(50도)로 상체 반동을 조절합니다. `Attack weapon alignment`의 `Correct Attack Blade Axis` 및 `Attack Blade Axis In Hand`(기본 0,1,0)는 공격 중 칼날 방향만 맞춥니다. 손잡이의 잡는 지점과 평소/방어 시 장비 위치는 유지합니다.
- `ReviewMouseSwordCombo.Capture`는 원래 클립 전 구간과 실제 Animator 3연격 블렌딩을 정면·옆면에서 렌더링합니다. GPU의 오래된 기본 자세가 보이지 않도록 각 프레임의 변형 메시를 명시적으로 BakeMesh해 검수합니다. `Captures/SwordTimelineFront.png`, `SwordTimelineSide.png`, `SwordComboReviewed.gif`는 로컬 확인용이며 Git에서는 제외됩니다. GIF는 같은 연속 캡처의 정면/옆면을 붙인 것입니다.
- `test_attack_torso.cs`의 각 타격 121개 시점 검사에서 현재 최대 기울기 12.8~16.9도, 비틀림 22.5~27.3도입니다. 런타임 상체 보정은 팔 로컬 회전을 건드리지 않으며, 공격 칼날 보정의 손잡이 위치 오차는 0.000001m 이내였습니다. 이 수치 검사만으로 시각적 완성도를 판단하지 않고 전 구간 화면 검수와 함께 사용합니다.
- 정지 전신 공격에서는 골반과 가슴을 다시 이중 제한하지 않도록 상체 전용 보정을 생략합니다. 임시 Humanoid 골반과 Rigify 골반의 90도 기준 축 차이를 보정하고, 기존 Idle의 루트 높이와 같은 기준에서 골반 위치를 구웠습니다. 원본 전체 길이 중 2%~82%를 사용해 긴 대기 구간을 줄였습니다.
- 발 접지는 실제 저장된 Generic 클립을 다시 샘플링해 보정합니다(접지 위치 곡선 약 240Hz). `test_sword_grounding.cs`의 121시점 검사에서 발 높이 오차는 1타 1.56mm, 2타 .26mm, 3타 .63mm였습니다. 이 검사는 각 단독 클립의 접지 검사이며, 모든 이동·전환 상황에서 완벽한 발 고정을 보장하는 것은 아닙니다.
- 현재 화면 검수 자료는 `Captures/SwordStanceFinalFront.png`, `SwordStanceFinalSide.png`, `SwordMovingFinal.png`, `SwordComboStanceReviewed.gif`입니다. 바닥을 함께 표시했고, 정지 전신 3연격과 이동 중 상체 공격을 따로 검수했습니다. 기존 `SwordComboReviewed.gif`는 이전 상체-only 버전입니다.
- `test_sword_combo.cs`로 실제 로컬 호스트의 장비 획득, 1→2→3 진행, 4타 예약 방지, 마무리 대기, 입력 중단·초기화, 방어/맨손 취소, Animator 재생을 검증했습니다. 각 타격은 서버 판정 후 ClientRpc로 재생합니다. 별도 PC 클라이언트 동기화는 추가 검사가 필요합니다. 이번 변경은 공격 모션과 연계 입력 연결이며 새 데미지·피격 판정은 추가하지 않았습니다.

- 캐릭터는 맨손으로 시작합니다. 출구 옆 `Sword and Shield Equipment Rack` 앞으로 다가가 E를 누르면 기존 바늘검·병뚜껑 방패를 한 세트로 장착합니다.
- 거치대는 소모되지 않으며 각 플레이어가 독립적으로 장비를 받습니다. 획득 전에는 Q로 장착할 수 없고, 획득한 뒤에는 Q로 맨손/검·방패를 전환합니다. 장비 획득은 현재 연결 세션에서 다음 씬으로 이어지며, 재접속 시에는 다시 획득해야 합니다.
- 거치대는 기존 허수아비 메시를 재사용한 코르크 장비 마네킹입니다. 굽힌 팔과 손에 바늘검·방패를 들고 있으며 고정 오브젝트입니다. 원래 훈련용 허수아비는 변경하지 않았습니다. 표시용 검·방패에는 전투/잡기/네트워크 컴포넌트를 복제하지 않았습니다. 실제 장착은 기존 캐릭터 소켓과 공격·방어 동작을 사용합니다.
- 외형은 거치대의 `Cork equipment mannequin` 및 `Display equipment - visual only` 자식에서 조정합니다. 이전 나무판 외형은 같은 프리팹의 비활성 `Timber frame`으로만 보존했습니다. 별도 백업 파일은 만들지 않았습니다.
- 현재 외형은 처음의 단순한 코르크 장비 허수아비로 복원했습니다. 추가 장식 그룹 `Cork equipment mannequin → Handcrafted details`는 비활성 상태로 보존하며, 인스펙터에서 다시 켤 수 있습니다. 검의 12% 확대·정리된 재질, 현재 배치, 장착 기능은 유지합니다.
- 검은 마네킹/캐릭터/무기 프리팹 모두 잡는 위치를 유지하며 12% 확대했습니다. 원본의 조각난 갈색·흰색 텍스처 대신 `Assets/Model/Weapons/Materials/NeedleSword_CleanSurface.asset`에서 칼날·가드를 금속, 손잡이를 짙은 갈색으로 분리했습니다. 원본 FBX와 텍스처는 보존합니다. `NeedleSword_BrushedSteel.mat`의 Base Color/Metallic/Smoothness, `NeedleSword_DarkGrip.mat`의 Base Color를 인스펙터에서 조정할 수 있습니다. 크기는 각 `Needle_Sword` Transform에서 조정합니다.
- 씬의 거치대 → `Lobby Equipment Rack`: `Interaction Range`(기본 1.65m), `Interaction Point`, `Require Line Of Sight`, 안내 문구와 근접 조명 강도를 조정합니다.
- `Assets/Prefabs/NetworkMouse.prefab` → `Network Mouse Player` → `Equipment`: `Equipment Interact Key`(E), `Equipment Toggle Key`(Q), `Show Equipment Prompt`를 조정합니다. `Start With Weapon`은 기본 꺼짐입니다.
- 거치대 프리팹: `Assets/Prefabs/Environment/LobbyEquipmentRack.prefab`. 생성 메뉴는 기존 씬의 거치대를 덮어쓰지 않습니다. 이후 모양과 위치는 씬/프리팹에서 수정합니다.
- `test_equipment_rack.cs`: 실제 로컬 호스트의 맨손 생성, 획득 전 장착 차단, 거리/장애물 차단, 획득/장비 전환/잡기 복원과 서버 생성 캐릭터 두 마리의 추가 획득을 확인했습니다. 실제 `MultiplayerTest` 씬 이동 후 로컬 호스트의 획득·장착 유지도 확인했습니다. 별도 PC 클라이언트 연결과 실제 키 입력 검사는 추가로 필요합니다.

### 게임 중 소품 잡기

MouseLobby 씬은 배치용 환경 프리팹을 풀고 32개 이동 가능한 물건으로 재구성했습니다. 원본 환경 프리팹은 고정형 배치 자료로 그대로 보존합니다. 씬의 `Movable Lobby Props` 아래에서 각 물건을 편집합니다. 러그 3개는 `Fixed Lobby Rugs`에 고정했습니다.

- 처음에는 맨손입니다. 장비를 들고 있다면 Q로 맨손 전환 → 가까이 다가가 물건을 바라보고 좌클릭을 누른 채 이동 → 놓으면 손에서 떨어집니다.
- 의자, 책, 지도, 초상화, 바늘, 상자, 치즈, 단추, 랜턴 등을 물건 단위로 잡습니다. 러그·벽·바닥·부착된 표지판/조명/배너는 고정입니다.
- `Fixed Lobby Rugs → Lobby Floor Decoration`은 장판 3개의 캐릭터 캡슐 충돌만 무시합니다. 소품을 받치는 충돌은 유지하고, 캐릭터 접지 검사는 장판 대신 실제 바닥을 사용합니다. 새로 접속한 캐릭터에도 적용됩니다. 컴포넌트를 끄면 원래 장판 충돌이 복원됩니다.
- `test_rug_walking.cs`로 다른 장애물을 잠시 제외한 장판 3개의 경계 이동을 실제 플레이어 캡슐로 검사했습니다. 장판을 끈 바닥 기준과 이동 속도·높이가 같고, 낙하 소품 지지도 유지됐습니다. 전체 씬의 작은 소품 충돌이나 별도 PC 접속 검사를 대신하지는 않습니다.
- 테이블·수납장 Mass는 8, 의자는 2입니다. 혼자 들기 힘든 가구도 끌 수 있습니다. 한 물건을 동시에 여러 명이 드는 기능은 이번 네트워크 버전에 포함하지 않습니다.
- 각 물건의 `Rigidbody → Mass`로 무게를 바꿉니다. `Grabbable Object → Mass From Size`는 꺼져 있어 수동 무게를 유지합니다.
- `Grabbable Object → World Collision Skin`은 위치 보정 시 벽/바닥 앞에서 남길 간격입니다(기본 .01m). 큰 물건이 몸과 겹칠 때 아래로 밀지 않고 옆으로 분리하며, 회전 위치 보정에는 Rigidbody sweep 검사를 적용합니다. 손을 낮게 내릴 때 지지면을 뚫는 하향 힘도 제한합니다.
- `NetworkMouse → Mouse Grabber → Carried Object Body Clearance`에서 잡은 물건용 몸통 반경(.26m), 높이(.8m), 어깨 기준 중심을 조절합니다. 앞쪽으로 치우친 이동용 캡슐은 변경하지 않습니다. 벽에 막힌 이동 비율만큼 회전하고, 바닥 윗면 검사로 낮은 잡기 위치의 침투를 보정합니다.
- 걷기 중 회전 보정은 이미 물리로 이동한 캐릭터 위치를 중복 적용하지 않습니다. 가벼운 단독 소품은 `Grip Position Tolerance`(.025m)/`Grip Correction Speed`(12m/s)로 충돌 검사 후 손 가까이 보정합니다. `Minimum Carry Forward Distance`(.26m)는 막힌 물체를 잡은 캐릭터가 물체를 통과해 걷는 것을 막는 거리입니다. 무거운/공동 소품은 힘으로 끄는 방식을 유지합니다. 재획득 시 손 접촉점도 새로 계산합니다.
- 카메라는 가운데 버튼(휠 클릭)을 누른 채 움직여 회전합니다. 우클릭은 방패 막기, 스크롤은 줌입니다. `Main Camera → Player Free Camera → Orbit Button`에서 변경할 수 있습니다. 카메라 회전 중에는 잡은 물건의 높이 조절 입력을 잠시 무시합니다.
- `test_walking_hold.cs`는 실제 Rigidbody 3m/s 이동과 Animator 걷기 평가를 함께 실행해 정지·회전·반복 잡기의 양손 접촉 간격을 검사합니다. 벽에 막히거나 팔 길이 제한에 걸린 경우 작은 일시적 접촉 오차는 남을 수 있습니다.
- 추가 회귀 검사: `test_hold_contact.cs`는 실제 치즈 메시와 양팔로 잡기·이동·방향 전환 180단계를 검사합니다. `test_ready_player_count.cs`는 임시 서버 연결로 0~3명 표시/준비 및 퇴장 초기화를 검사합니다. 별도 PC 통신 검사는 아닙니다.
- `Network Grabbable → Keep Initial Arrangement`는 시작하자마자 장식이 쓰러지는 것을 막습니다. 처음 집거나 받침대를 움직이면 물리 시뮬레이션이 활성화됩니다.
- 한 번에 한 플레이어의 잡기를 서버가 승인합니다. 위치/회전은 약 20Hz로 서버에 전달되고, 다른 클라이언트에서는 보간합니다. 접속 종료 또는 요청 중단 시 잡기 점유가 해제됩니다.
- 호스트 명령 경로의 35개 잡기/놓기 및 치즈 물리 이동을 확인했습니다. 별도 PC 클라이언트 연결 테스트는 추가로 필요합니다.
- 바닥 통과 회귀 검사: 현재 소품 32개 모두 4m 하향 위치 보정을 바닥 앞에서 차단했고, 각 8방향 몸통 겹침에서도 바닥 침투가 없었습니다. 동일 치즈 충돌체의 낮은 잡기·급회전 물리 검사도 240단계(4.8초) 통과했습니다. 재검사 스크립트는 `ArtEdits/MouseLobby/test_grab_floor.cs`이며, 일시정지한 호스트 Play 모드에서 Unity MCP execute_code 본문으로 실행합니다.

현재 씬에서 이미 소품을 구성했으므로 `Make Lobby Props Grabbable` 생성 메뉴를 다시 실행할 필요는 없습니다. 이후 배치는 생성된 씬에서 직접 편집합니다. 씬을 통째로 재생성하면 수동 배치 변경을 잃을 수 있습니다.

모델 약 17.1만 삼각형, 17개 재질, 공유 컬러 아틀라스 1장입니다. 모바일/저사양 최적화나 LOD 제작까지 완료한 상태는 아닙니다. Blender 재질의 기본 색은 베이크했지만 Blender와 Unity 조명 결과가 완전히 같지는 않습니다.

`prepare_playable_lobby.py`는 v01을 읽어 새 Blender 파일과 Unity 모델/아틀라스를 생성합니다. 재실행 시 해당 생성 파일은 갱신됩니다. Unity 생성 메뉴 `Tools/Mouse Game/Create Playable Lobby (new scene only)`는 기존 MouseLobby 씬이 있으면 덮어쓰지 않습니다.

## 2026-10-14 공격 체형 보정

- 원본 `1Hand_Up_Attack_A_1/2/3.fbx`는 보존하고 쥐용 상체/전신 `.anim` 6개를 재생성했습니다.
- 과한 골반 회전·스쿼트·목 흔들림을 줄이고, 짧은 팔의 검 궤적과 관절 회전 속도를 제한했습니다.
- `Assets/Animations/MouseSwordAttackTuning.asset`을 선택하면 보정 값을 Inspector에서 변경할 수 있습니다. 에셋 컨텍스트 메뉴 `Apply settings and rebuild attack clips`로 클립에 적용합니다. 기존 클립이 갱신되며 원본 FBX는 바뀌지 않습니다.
- 런타임 `NetworkMousePlayer`의 `Sword Attack Speed`, `Combo Link Point`, `Full Body Attack Motion`, `Attack Head Stability`도 Inspector에서 조절할 수 있습니다. 기본 재생 속도 2.05, 연결 지점 0.72, 머리 안정화 0.6입니다.
- 공격 레이어의 `Empty`에도 기존 Idle 클립을 배정했습니다. null 모션에서 바인드 자세의 높이가 섞이며 공격 진입 시 약 44cm 내려가던 전환 문제를 없앴습니다.
- 실제 Animator 120Hz 검사에서 단발/3연격의 대기 복귀를 확인했습니다. 최저 발바닥 높이 오차는 단발 약 1mm 이하, 3연격 전환 약 7.6mm이며 전환 중 최대 약 2.2cm 상승은 남아 있습니다. 두 발을 모두 고정하는 발 IK를 추가한 것은 아닙니다.
- `test_sword_motion.cs`, `test_sword_grounding.cs`, `test_attack_animator_feet.cs`로 연속 궤적/접지/전환을 재검사합니다. `ReviewMouseSwordCombo`는 실제 Animator 파라미터 전환으로 정면·측면·이동 프리뷰를 생성합니다.
- 최종 확인용 정면/측면 GIF는 무시된 `game_project_Mouse/Captures/MouseAttackRefined.gif`에 생성했습니다.

## 2026-10-15 공격 양발 안정화

- 기존 보정은 최저 발바닥 높이만 맞췄고, 발끝 위치 이동(약 30~36cm)과 발 회전(약 37~55도)은 남아 있었습니다. 정지 공격은 양발의 Idle 위치·방향을 유지하고 골반 반동을 무릎으로 받도록 다시 구웠습니다.
- `MouseSwordAttackTuning.asset`의 `Plant Attack Feet`, `Stance Lowering`(0.025m), `Stance Recoil`(0.012m)로 클립의 디딤 자세를 조절하고 컨텍스트 메뉴로 재생성할 수 있습니다. 검 원본 FBX는 보존했습니다.
- `NetworkMouse` 프리팹의 `MouseAttackFootPlant`는 실제 Animator의 진입·연격·복귀 블렌딩 동안 접지를 유지합니다. `Plant Stationary Attacks`와 `Plant Strength`를 Inspector에서 조절합니다. 걷기·달리기·점프·방어에는 개입하지 않습니다.
- `test_attack_foot_stability.cs`는 단독 클립을 240분할로 검사합니다. 양발/발끝 위치 오차는 최대 약 0.51mm, 방향 오차는 표시 정밀도상 0도였고 골반 반동 약 6cm는 유지됐습니다.
- `test_attack_animator_feet.cs`는 실제 Animator와 런타임 접지 컴포넌트를 120Hz로 검사합니다. 단발·3연격의 최대 발끝 위치 오차 약 3.4mm, 각도 변화 약 1.42도이며 대기 복귀와 이동/점프/방어 비개입 검사를 통과했습니다. 완전히 정지시킨 로봇 하체가 아니라 작은 무게 이동을 유지하는 제자리 공격입니다.
- 발 확대 정면/측면 프리뷰: 무시된 `game_project_Mouse/Captures/MouseAttackFeetPlanted.gif`. 전신 프리뷰: `MouseAttackStancePlanted.gif`.

## 2026-10-16 원본 공격 궤적 복원

- 원본 FBX 3개는 보존했습니다. 2%~82% 잘라 쓰던 구간을 전체 길이(2.40/2.60/2.00초)로 되돌렸고, 기존 쥐용 상체/전신 `.anim` 6개를 갱신했습니다. 실행 중에는 기본 1.25배속, 연계 지점 0.82를 사용합니다.
- 검 팔은 임시 Humanoid의 제한된 근육값 대신 원본 어깨·위팔·아래팔·손의 해부학적 축을 가슴 기준으로 옮깁니다. 서로 다른 FBX 바인드 축을 그대로 복사하지 않습니다. 앞쪽 원뿔 제한과 팔 속도 제한은 기본 해제했습니다. 쥐의 뼈 길이는 그대로입니다.
- 칼날은 손가락 방향(손 로컬 Y)이 아니라 엄지/검지 쪽(손 로컬 Z)으로 보정합니다. 원래 손잡이 위치는 유지하며 Idle/방어 장비 위치는 바꾸지 않습니다.
- `MouseSwordAttackTuning.asset`: `Preserve Source Sword Arc`, `Source Start/End`, `Sword Arm Motion`, `Entry Blend Fraction`, `Recovery Blend Start`, `Fit Sword To Head`, `Head Clearance`, `Maximum Arm/Wrist Clearance Angle`, `Clearance Smoothing Seconds`를 Inspector에서 바꿉니다. 컨텍스트 메뉴 `Apply settings and rebuild attack clips`로 기존 클립을 갱신합니다.
- 공격 본동작은 유지하고 시작 8%와 마지막 14%에서는 쥐의 기존 무기 대기 자세에 이어집니다. 머리를 피하는 추가 보정만 시간적으로 부드럽게 만들며 원본 타격 자체를 저역통과 필터나 속도 제한으로 누르지 않습니다. 머리 회피는 편집 시 클립에 굽고 런타임 물리 충돌체를 추가하지 않습니다.
- `NetworkMouse.prefab → Network Mouse Player`의 재생 속도 1.25, 연계 0.82, 머리 안정화 0.35가 현재 기본입니다. 이전 양발 접지와 이동/공중 상체 공격, 방어 및 맨손 기능은 유지합니다.
- `test_sword_source_fidelity.cs`는 시작/복귀 블렌드를 제외한 본동작의 팔·손 방향, 팔꿈치 굽힘, 전체 길이를 비교합니다. 팔꿈치 굽힘 오차는 약 0.003도 이하입니다. 머리 회피에 필요한 팔·손목 방향 차이는 별도로 보고합니다.
- `test_sword_motion.cs`는 실제 프리팹 재생 속도를 읽습니다. 원본 축 변환만의 최대치는 약 31.6도/60Hz 환산 프레임이므로 옛 30도 제한 대신 35도를 회귀 기준으로 사용합니다. 현재 1/2/3타 최대치는 16.0/31.2/25.0도입니다. 실제 Animator 단발/연격 발 위치 오차는 약 3.5mm 이하, 발 회전은 약 0.94도 이하이며 대기 복귀·이동/점프/방어 비개입을 확인했습니다.
- `test_sword_head_clearance.cs`는 실제 변형 머리 표면과 칼날 중심선의 교차 진단입니다. 현재 각 121시점 중 1타 6, 2타 10, 3타 2시점의 교차가 남습니다. 전신/모든 전환의 무관통을 보장하는 상태는 아닙니다. 원본 느낌을 유지하는 보정과 겹침 완전 제거는 별도 검수 대상입니다.
- 실제 Animator 정면/측면 90시점 프리뷰는 Git에서 제외된 `game_project_Mouse/Captures/MouseSourceSword.gif`입니다. 실제 로컬 호스트에서 장비 획득, 1→2→3 입력 예약, 4타 방지, 방어/맨손 취소 및 대기 복귀를 재검사했습니다. 별도 PC 네트워크 검사는 아닙니다.

### 2026-10-16 추가 — 칼끝 궤적과 고정 그립

- 칼날이 위로 서 있는 시간이 길던 기존 방향을 재검토했습니다. 새 `Blade Direction In Retargeted Hand`는 `(0, 1, -1)`(자동 정규화)이며, 들어 올림 → 앞쪽 베기 → 아래쪽 마무리로 이어지는 고정 그립 기준입니다. 원본 FBX에는 실제 무기 메시가 없으므로 이 방향은 시각 비교로 정한 쥐용 아트 보정입니다.
- `Bake Weapon Grip`을 켜고, 기존 검 소켓을 움직이는 대신 손목 키에 고정 그립 변환을 굽습니다. `NetworkMousePlayer.Correct Attack Blade Axis`는 자동으로 꺼집니다. Idle/방어 소켓 위치는 바꾸지 않았으며 공격 진입·연격·복귀에도 검과 손이 함께 회전합니다. 이전 런타임 칼날 정렬은 선택 가능한 레거시 기능으로 남습니다.
- 원본의 골반 상대 가슴 움직임을 척추 3개에 분배하는 `Preserve Source Torso`를 추가했습니다. `Source Torso Motion` 0.7, `Maximum Torso Yaw` 32도, `Maximum Torso Lean` 10도로 원본의 회전 흐름을 살리되 허리를 크게 숙이지 않습니다. 원본의 전체 루트 회전은 복사하지 않습니다.
- `Blend Only First Strike Entry`가 켜져 있으면 첫 타격만 낮은 무기 대기 자세에서 진입합니다. 2·3타는 원본 준비 동작으로 바로 이어집니다. 기존 연계 입력, 속도 1.25, 연결 지점 0.82는 유지합니다.
- 머리 회피의 추가 팔 회전은 최대 20도, 추가 손목 회전은 0도로 줄였습니다. 보정 후 본동작 검사에서 팔 방향 차이 최대 약 0.18도, 고정 그립 변환을 제외한 손목 방향 차이 최대 약 0.17도, 팔꿈치 굽힘 차이 약 0.003도 이하였습니다. 이 수치는 척추/그립 아트 보정을 되돌린 해부학적 팔 동작 기준이며 원본과 칼끝의 절대 월드 궤적이 동일하다는 뜻은 아닙니다.
- `test_sword_head_clearance.cs`: 현재 세 클립 각각 121시점에서 칼날 중심선·머리 표면 교차 0. `test_attack_blade_blends.cs`: 실제 Animator 단발 137시점, 정지 연격 314시점, 이동 연격 314시점에서 교차 0, 소켓 위치/회전 변화 0 및 Empty 복귀를 확인했습니다. 두께가 있는 칼날 전체/몸통/모든 게임 플레이 상황의 무관통을 보장하는 검사는 아닙니다.
- 발 접지·상체 제한·원본 팔 동작·연속 회전 속도 회귀 검사를 통과했습니다. 새 정면/측면 90시점 프리뷰는 Git 제외 파일 `game_project_Mouse/Captures/MouseBladeArcRefined.gif`입니다. 앞의 `MouseSourceSword.gif`는 이전 그립 버전입니다.

### 2026-10-16 추가 — 팔과 함께 쓰는 몸통·골반

- 골반 회전을 단순 제한값으로 자르면서 회전이 멈춰 보이던 구간을 연속 사인 압축으로 바꿨습니다. `Continuous Pelvis Turn`으로 선택하며 `Pelvis Yaw` 28도, `Pelvis Lean` 8도입니다. 원본의 전체 루트 회전은 복사하지 않습니다.
- `Source Torso Motion` 0.95, `Maximum Torso Yaw` 42도, `Maximum Torso Lean` 12도로 가슴·어깨의 원본 반동을 더 살렸습니다. 머리 안정화는 0.2로 줄여 몸과 함께 따라옵니다.
- 원본 골반의 내려앉음을 `Source Crouch Scale` 0.25, `Maximum Source Crouch` 0.025m로 반영합니다. `Stance Recoil` 0.018m, 수평 이동 배율 0.2/최대 0.095m로 무릎 굽힘과 체중 이동을 늘렸습니다. 설정은 `MouseSwordAttackTuning.asset` Inspector에서 변경하고 컨텍스트 메뉴로 재생성합니다. 원본 FBX는 보존했습니다.
- 단독 클립의 골반 이동은 이전 약 0.061m에서 약 0.104m로 늘었고, 발끝 위치 오차는 0.60mm 이하입니다. 실제 Animator 단발/연격 전환의 발 위치 오차는 3.5mm 이하, 발 회전은 0.94도 이하였습니다. 칼날 중심선·머리 교차 및 소켓 고정 회귀 검사도 통과했습니다.
- `test_attack_live_body.cs`는 실제 로컬 호스트의 Update/Animator를 관찰합니다. 강제 레이어 설정 없이 공격 0.75초 동안 전신/상체 레이어 1.0, 골반 이동 0.053m·회전 14.6도를 확인했습니다. 별도 PC 네트워크 검사는 아닙니다.
- Git 제외 비교 GIF `game_project_Mouse/Captures/BodyPowerCompare.gif`: 왼쪽은 이전, 오른쪽은 수정 후입니다. 같은 Animator 연격 시점으로 비교합니다. 실제 플레이 일시정지 캡처는 `BodyPowerLive.png`입니다.

### 2026-10-16 재검토 — 회전 방향과 디딤 복원

- 앞의 전신 강도 조정도 시각적으로 부자연스러웠습니다. 원본은 발을 옮기고 방향을 바꾸는 공격인데 양발 Idle 고정으로 만들었던 점을 수정했습니다. 골반 사인 압축은 원본 회전 90도 이후 방향을 되돌리므로 폐기하고, 누적 heading을 연속 압축하는 방식으로 교체했습니다. `Source Heading Scale` 0.2로 조절합니다.
- `Preserve Attack Steps`를 켜고 원본에서 리타겟된 발 이동 일부를 복원합니다. `Attack Step Motion` 0.35, `Maximum Attack Step` 0.10m, `Maximum Attack Foot Lift` 0.045m입니다. 공격 준비/복귀에서 골반도 팔과 함께 Idle로 블렌드합니다. 원본과 같은 전체 루트 회전/큰 전진은 아닙니다.
- 프리팹의 `MouseAttackFootPlant.Follow Authored Footsteps`는 발을 Idle 위치로 끌어당기지 않고 발목 하강만 제한합니다. 걷기/달리기/공중/방어 비개입은 유지합니다. 원래 양발 고정 모드를 쓰려면 클립의 `Preserve Attack Steps`와 런타임의 `Follow Authored Footsteps`를 함께 끄고 재생성합니다.
- 실제 Animator 단발/연격 검사: 발 이동 최대 10.06cm, 방향 변화 최대 5.61도, 최저 발바닥 오차 -1.3mm~+15.3mm, Idle 복귀 확인. 새 디딤이 의도된 동작이므로 테스트는 이전 무이동 기준 대신 설정된 이동 예산과 최종 복귀를 검사합니다. 블렌딩 중 작은 바닥 간격은 남습니다.
- 단발/정지연격/이동연격의 칼날 중심선·머리 교차 0, 검 소켓 변화 0. 팔의 연속 회전 검사와 컴파일 오류 검사 통과. 정면/측면 Animator 프리뷰는 Git 제외 `game_project_Mouse/Captures/BodyStepReview.gif`입니다. 검사 통과가 미술적 자연스러움을 보장하지는 않습니다.

### 2026-10-16 공격 속도와 자세 정리

- `Attack Clip Seconds` (1.25 / 1.20 / 1.45초)와 단조 증가하는 `Attack Timing` 곡선을 추가했습니다. 1.25배속에서 실제 단발 길이는 1.00 / 0.96 / 1.16초입니다. 기존 전체 포즈를 유지하면서 준비/베기/후속/회수 구간의 시간을 다르게 배분합니다. 길게 머무는 후속 구간을 압축하고, 원본 FBX는 변경하지 않습니다.
- 프리팹 `Combo Link Point` 0.72, `Combo Queue Start` 0.08, 레이어/Animator 전환 0.065초입니다. 서버가 변경된 클립 길이로 공격 시간을 계산하므로 새 길이가 연격과 클라이언트 재생에 함께 적용됩니다. 3연격 약 2.57초.
- 가슴 비틀림 최대 42→28도, 가슴 기울기 12→8도, 골반 기울기 8→6도로 줄였습니다. 골반 회전의 원본 반영을 늘리고, `Strike Forward Lean` 5도로 준비 때 살짝 뒤에 싣고 베는 순간 앞으로 기울입니다. 작은 디딤은 유지합니다.
- Animator 단발/연격/이동 공격과 전환에서 칼날 중심선·머리 교차 0, 소켓 변화 0, Idle 복귀를 확인했습니다. 공격 레이어가 완전히 꺼진 기본 걷기 자세에서는 3시점의 교차가 관찰되어 별도 기록합니다. 모든 장비 자세의 무관통을 뜻하지 않습니다. 발바닥 높이 오차는 연격 -1.4mm~+13.7mm, 단발 -0.5mm~+6.9mm입니다.
- 정면/측면 프리뷰 `Captures/SwordPunchy.gif`는 실제 Animator 타이밍에 맞춰 프레임당 평균 32ms로 저장했습니다. GIF 10ms 단위 반올림을 분산합니다. Inspector에서 타격 길이/곡선/전환/전방 기울기를 바꾸고 재생성할 수 있습니다.

### 2026-10-16 쥐 체형용 주요 자세 재작성

- 속도/회전 제한만으로는 사람용 동작의 어색함이 해결되지 않아 `Use Mouse Combat Poses` 모드를 추가했습니다. 대각 베기 → 가로 베기 → 내려베기의 준비/타격/마무리/회수 자세를 쥐의 팔 길이와 머리·배 크기에 맞춰 다시 작성합니다. 이 모드의 팔·몸통은 원본 키를 그대로 옮긴 결과가 아닙니다. 원본 FBX는 보존하며 옵션을 끄면 기존 리타겟 경로를 사용합니다.
- `MouseSwordAttackTuning.asset`의 `First/Second/Third Strike`에서 각 키의 `Time`(출력 클립 정규화 시간), `Hand`(캐릭터 기준 미터), `Blade`(캐릭터 기준 방향), `Hip/Chest Yaw`, `Lean`, `Crouch`를 편집합니다. 재생성은 기존 컨텍스트 메뉴입니다. 앞/뒤 키의 시간 간격을 반영한 Hermite 보간으로 타격·후속 자세에서 멈추지 않게 합니다.
- 손 도달 거리는 팔 길이의 96%로 제한하고 팔꿈치는 몸 바깥쪽을 향하게 합니다. 아래팔 회전과 손목 굽힘을 분리하고, 관절 회전 속도 제한으로 준비 동작의 급회전을 줄였습니다. 오른발은 6.5cm 디딤에 작은 들림을 주고 왼발로 받칩니다. 마지막에는 기존 Idle 팔 자세로 복귀합니다.
- `NetworkMousePlayer`의 `Equipped Sword Carry` 설정은 공격 후 걷기/달리기로 복귀할 때 손을 낮추고 칼끝을 바깥쪽으로 유지합니다. 팔 이동 65% 보정이며 원래 걷기 흔들림 일부를 유지하고, 공격/방어 가중치에 따라 빠집니다. 소켓은 손에 고정됩니다.
- 마지막 검증: 단발/정지 연격/이동 연격과 기본 걷기 복귀 구간의 칼날 중심선·머리 표면 교차 0, 소켓 변화 0, Idle 복귀 확인. 관절 회전 최고치 약 19.6~22.8도/60Hz 환산 프레임. 발 접지·이동/공중/방어 비개입 검사를 확인했습니다. 모든 상황/전체 칼날 두께의 무관통을 보장하는 검사는 아닙니다.
- 실제 로컬 호스트 검사도 수행했습니다. 첫 시도는 에디터 갱신 2프레임으로 불충분하여, Game View 포커스와 시작 전 워밍업 후 재검사했습니다. 실제 164프레임에서 상체/전신 레이어 1.0, 골반 이동 6.1cm·회전 12.2도, 접지 상태를 확인했습니다. Play 모드를 종료했고 씬을 저장하지 않았습니다.
- 프리뷰 `Captures/MouseAuthoredCombat.gif`(정면/측면), 실제 게임 캡처 `MouseAuthoredCombatLive-1.png`. 출력 클립은 120Hz 타임라인으로 샘플링해 이전 240Hz 원본 시간 재샘플링의 불필요한 키 증가를 줄였습니다. source-fidelity 검사는 이 모드에서 명시적으로 건너뛰며, 직접 리타겟 모드에서만 적용합니다.

## 보존된 초안 v01

`MouseLobby_v01.blend`를 Blender 5.0 이상에서 엽니다. F12로 렌더링할 수 있습니다.

- 환경 모델 초안입니다. 실제 쥐 캐릭터, 네트워크 대기방 기능, 충돌체는 포함하지 않습니다.
- 약 1.6유닛 높이의 기존 캐릭터를 기준으로 잡은 공간입니다. 방 지름 약 10.6유닛.
- 벽은 내부를 보기 위한 전면 개방형입니다. 뒤쪽 쥐구멍에는 실제 아치형 구멍이 있습니다.
- 과자통 벽, 출구, 테이블, 지도, 의자, 러그, 수납장, 훈련 인형, 무기 거치대, 조명은 컬렉션별로 편집할 수 있습니다.
- 재질은 Blender 절차적 재질입니다. Unity로 옮길 때는 텍스처 베이크 또는 Unity 재질 변환이 별도로 필요합니다.
- 기존 Unity 씬과 에셋은 변경하지 않았습니다. 생성 이미지와 동일한 완성품이 아닌 첫 번째 환경 아트 패스입니다.

파일은 이 폴더 하나에 모읍니다. `build_mouse_lobby.py`를 실행하면 같은 이름의 결과물을 갱신합니다.
# Original first-strike fitting (2026-10-17)

Live Game View grip correction: local Mirror host was started in MouseLobby, equipment acquired through the rack, and the actual player attack was inspected at preparation/finish with a temporary front camera. This revealed a separate static grip-roll error: the thin blade-face normal was about 63.4 degrees away from the cut-plane normal, even after the dynamic axial-roll fix. `NetworkMouse.prefab` > `RightHandWeaponSocket` is now rolled +63.4034 degrees around the actual blade axis, preserving the handle anchor at 11 percent of mesh length. Previous socket quaternion (-.50939030,-.53324450,-.49043020,-.46438150), position (.00018000,.00012000,.00040000); corrected quaternion (-.17566720,-.69771310,-.68493870,-.11487560), position (.00056130,.00038029,.00036641). Attack clips were not rebaked for this fixed grip calibration. The saved prefab was re-spawned in a fresh local host and visually rechecked; actual Game View capture: `Captures/LiveSwordSavedGripAttack.png`. Play mode was stopped afterward, so test camera/player transforms are not persisted. `test_planar_first_cut.cs` now verifies face-plane alignment as well as axial stability. An additional finding was that MouseIdle itself raises both upper arms to around 86 degrees from downward at normalized .5; this source Idle gesture was not changed as part of the grip correction.

Blade axial-roll correction: the earlier planar arm solution turned the sword approximately 78.8 degrees around its own length axis. The forward hand path is now separated from the complete grip orientation: blade/guard orientation is parallel-transported from the load pose, while the elbow circle and forearm roll are fitted to it. If the safe hand location would exceed `Maximum Combat Wrist Bend` (40 degrees), the hand target moves toward a neutral-grip reachable location rather than forcing more wrist bend. The new result measures .10 degrees axial roll, 39.78 degrees maximum local wrist change, no reverse blade-tip travel, plane deviation .0021, and peak joint change 22.3 degrees/60Hz equivalent. The blade socket and model local rotation remain unchanged. Stationary/walking attack-transition blade centerline tests pass; the previously noted two base-only walking-carry contacts remain outside attack curves. This supersedes the previous claim that the wrist/elbow local rotations are fixed throughout the planar stroke. Review: `Captures/StableBladePlaneReviewed.gif`; grip detail: `Captures/StableBladePlaneGrip.png`.

Planar-cut rewrite: `Planar First Strike` now replaces strike 1's finished arm curves after source retargeting, before retiming. The source sample at .28 supplies elbow flexion/wrist grip only. Preparation ends at .16 source time, one forward planar rising cut ends .35, hold ends .46, separate recovery ends .90. `Planar Load Blade` (.65,-.65,.4) and `Planar Finish Blade` (-.6,.7,.4) define character-local blade directions. A continuous whole-arm roll with `Planar Elbow Outward Bias` 1.2 keeps the hand forward as the blade crosses the front; no local wrist or elbow rotation is added during the cut. `test_planar_first_cut.cs` measures the actual equipped blade: plane deviation .0022, reverse tip travel 0m, relative elbow/wrist rotation 0 degrees during the cut. First-cut body centerline query and arm continuity checks pass (peak joint change 21.4 degrees per 60Hz equivalent). Body drive, feet, grip socket and 1.55-second weighted timing are retained. Old source arm curves only determine the sampled pose; they no longer directly drive the finished cut. Review: `Captures/PlanarRisingReviewed.gif`.

Weight/timing follow-up: `Retime Attacks` is enabled for the first-only rebuild, `Attack Clip Seconds.X` is 1.55 seconds. `Attack Timing` maps original phase to output phase: (0,0), (.08,.12), (.18,.30), (.32,.41), (.40,.47), (.48,.62), (.66,.80), (1,1), clamped-auto tangents. Wind-up is approximately .47 seconds, the rising cut .17 seconds, followed by slower settling/recovery. Source crouch influence .35, maximum crouch .03m and stance recoil .024m add a little knee/pelvis load; spatial swing corrections remain unchanged. First-attack full-body and standing/walking attack-transition blade queries pass. The walking base-only carry query reports two contacts after the attack has fully faded; this is outside the attack curves and is not claimed fixed. Review: `Captures/WeightedRisingReviewed.gif` (45ms per frame).

Forward wind-up follow-up: the new Inspector curve `Source Arm Windup Yaw` adds -40 degrees only around .14-.18 normalized source time, after the initial body-clearance transition. It fades back to zero by .35, preserving the established diagonal cut finish and body drive. This brings the long blade forward during preparation instead of globally rotating the entire attack. Whole-body blade and transition tests pass for standing and walking; peak arm-joint change is 18.9 degrees per 60 Hz equivalent frame. Review: `Captures/FrontWindupRisingReviewed.gif`.

Centering follow-up: source arm yaw is now -25 degrees (previously -15). Right-side anticipation is reduced to hip +5 degrees, chest +4 degrees and lateral pelvis shift +.012m; left-side follow-through remains unchanged. The safe holding-arm offset now also underlies walking carry blends to prevent transient body overlap when attack weight fades. First-strike stationary/walking full-body transition queries pass with no blade centerline crossings. Review: `Captures/CenteredRisingReviewed.gif`.

Whole-body drive follow-up: strike 1 now adds a right-side load followed by left hip/chest rotation and lateral pelvis weight transfer. Inspector controls are `First Strike Body Drive`, `First Strike Hip Yaw`, `First Strike Chest Yaw`, `First Strike Forward Lean` and `First Strike Weight Shift` in `MouseSwordAttackTuning.asset`. Hip anticipation peaks at +10 degrees/.12 time, follow-through -18/.42; chest +8/.14 to -14/.46, distributed across three spine joints. Lateral transfer is +.025m then -.04m. Original arm articulation and rising diagonal remain active. Source step influence is .5 with .095m horizontal and .04m lift limits. The foot-turn diagnostic includes the authored additive hip rotation budget rather than incorrectly treating all added pivot as foot instability. Full-body blade and Animator-transition clearance tests still pass for stationary and walking first attacks.

Body-clearance follow-up: equipped stationary carry now uses `NetworkMousePlayer` > `Holding Sword Arm Euler` (-35, 0, 15). The same whole-arm holding pose is baked into strike 1 entry/recovery so no independent wrist/socket correction is needed. The diagonal roll curve has an early wind-up guide at .05:30 and .14:15 degrees to avoid the thigh/belly while lowering the sword. `test_first_sword_body_clearance.cs` checks the full skinned character, and `test_first_sword_body_blends.cs` checks stationary/walking Animator entry and recovery. The queries check the actual blade centerline, excluding the handle contact region. Other attacks remain retained, not revalidated with the new holding pose.

Latest direction adjustment: first strike now rises from character-right low to character-left high. Source arm offsets are outward 25, forward -30 and yaw -15 degrees. `Source Arm Diagonal Roll` is a smooth additive whole-arm curve (0/.14: 0 degrees, .32: 65, .52: 60, .76/1: 0). It changes the swing plane, not the source elbow/wrist local animation. `test_rising_first_cut.cs` validates actual equipped blade-tip movement across the body. This supersedes the initial static arm offsets below.

The active first attack now uses UAL2 `Sword_Regular_A` and its recovery, at original timing (1.40 seconds). Directional hand-target IK, reach fitting, wrist grip baking and runtime blade-axis correction are disabled. Humanoid arm muscles transfer the original elbow/wrist articulation; the whole upper-arm chain is rotated 30 degrees outward and -18 degrees forward for the mouse silhouette. A 0.015-second arm filter suppresses the abrupt source wind-up change. Foot contact adaptation and full-body Idle isolation remain enabled.

Select `Assets/Animations/MouseSwordAttackTuning.asset` in Unity to edit `Use Anatomical Source Arm`, `Source Arm Outward Degrees` and `Source Arm Forward Degrees`. Use its context menu **Apply settings and rebuild attack clips**. `Rebuild First Strike Only` is enabled: strikes 2 and 3 remain unchanged. Previous tuning is recorded in `SwordTuningBeforeSourceFirstStrike.yaml`; it is a settings snapshot, not an imported Unity asset.

`NetworkMouse.prefab` > `NetworkMousePlayer` > `Sword Combo Length` is 1 for first-strike testing. Restore it to 3 after the remaining strikes are adapted. ACS has not been integrated. The review GIF uses isolated Animator playback with the actual equipped model, not a live multiplayer recording.

