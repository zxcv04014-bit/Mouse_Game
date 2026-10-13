# 과자통 구출 작전 본부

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

## 보존된 초안 v01

`MouseLobby_v01.blend`를 Blender 5.0 이상에서 엽니다. F12로 렌더링할 수 있습니다.

- 환경 모델 초안입니다. 실제 쥐 캐릭터, 네트워크 대기방 기능, 충돌체는 포함하지 않습니다.
- 약 1.6유닛 높이의 기존 캐릭터를 기준으로 잡은 공간입니다. 방 지름 약 10.6유닛.
- 벽은 내부를 보기 위한 전면 개방형입니다. 뒤쪽 쥐구멍에는 실제 아치형 구멍이 있습니다.
- 과자통 벽, 출구, 테이블, 지도, 의자, 러그, 수납장, 훈련 인형, 무기 거치대, 조명은 컬렉션별로 편집할 수 있습니다.
- 재질은 Blender 절차적 재질입니다. Unity로 옮길 때는 텍스처 베이크 또는 Unity 재질 변환이 별도로 필요합니다.
- 기존 Unity 씬과 에셋은 변경하지 않았습니다. 생성 이미지와 동일한 완성품이 아닌 첫 번째 환경 아트 패스입니다.

파일은 이 폴더 하나에 모읍니다. `build_mouse_lobby.py`를 실행하면 같은 이름의 결과물을 갱신합니다.
