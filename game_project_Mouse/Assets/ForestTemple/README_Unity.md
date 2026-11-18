# Forest Temple — Unity 가져오기 안내 (URP / PC)

Blender 원본: Mouse_Game_Entrance_EN29.blend  ·  내보낸 날짜: 2026-11-16 (Quest1 = EN22, Quest2 = EN23, LODs = EN20)

## 폴더 구성
- Models/ForestTemple_Entrance.fbx  : 입구길 (메시 약 2,200개, 바위·관목·나무는 공유 메시)
- Models/ForestTemple_Quest1.fbx    : 퀘스트1 광장 (퍼즐 오브젝트 포함)
- Models/ForestTemple_Quest2.fbx    : 퀘스트2 메두사 벽화 광장 (퍼즐 오브젝트 포함)
- Models/ForestTemple_Quest3.fbx    : 퀘스트3 레버·압력판 광장 (퍼즐 오브젝트 포함)
- Models/ForestTemple_Quest4.fbx    : 퀘스트4 그루터기·빨간 구슬 광장 (퍼즐 오브젝트 포함)
- Models/ForestTemple_BattleBridge.fbx : 전투다리 (아치 다리, 금색 문양 2, 경고 삼각형)
- Models/ForestTemple_MedusaTemple.fbx : 메두사 신전 (전투다리 끝에 연결, 89MB)
- Models/ForestTemple_LODs.fbx      : 관목·나무·꽃·고사리·횃불의 LOD0/1/2 메시 (씬에 직접 배치하지 않음)
- Textures/                          : 텍스처 57장 (BaseColor = sRGB, *Normal* = 노멀맵)
- Editor/ForestTempleImport.cs       : 가져오기 규칙 + LOD 그룹 생성 메뉴
- Scripts/ForestTemplePuzzleData.cs  : 퍼즐 데이터 컴포넌트

## 가져오는 순서
1. 이 ForestTemple 폴더 전체를 유니티 프로젝트의 Assets/ 안에 복사합니다. (폴더 이름 "ForestTemple"은 그대로 유지 — 가져오기 규칙이 이 이름으로 동작)
2. 스크립트 컴파일이 끝나면 Models 폴더에서 우클릭 > Reimport 를 한 번 해 주세요 (규칙이 적용된 상태로 다시 가져옴).
   - 재질은 Models/Materials 폴더에 URP Lit 으로 생성되고, 텍스처는 파일 이름으로 자동 연결됩니다.
3. 빈 씬에 ForestTemple_Entrance, ForestTemple_Quest1, ForestTemple_Quest2, ForestTemple_Quest3, ForestTemple_Quest4, ForestTemple_BattleBridge, ForestTemple_MedusaTemple 을 모두 (0,0,0) 에 놓습니다. 두 파일은 같은 월드 좌표를 쓰므로 그대로 이어집니다.
   위치를 옮기고 싶으면 빈 부모 오브젝트를 만들어 두 개를 같이 넣고 부모를 움직이세요.
4. 메뉴 Tools > Forest Temple > Build LOD Groups In Open Scene 을 실행하면 관목·나무·꽃·고사리·횃불에 LOD Group 이 붙습니다.
5. 정적 오브젝트는 전부 선택 후 Static 체크 (라이트맵/오클루전/배칭용). 퍼즐 오브젝트(버튼, 문짝, 표시등)는 Static 해제.

## 자동으로 처리되는 것
- COL_ 로 시작하는 오브젝트 → MeshCollider 추가, 렌더러 제거 (걸을 수 있는 바닥·계단, 난간, 광장 소품)
- 횃불 포인트 라이트 → 주황색, 강도 2.5, 범위 9m, 그림자 끔
- Blender의 q1_* 속성 → ForestTemplePuzzleData 컴포넌트
  - Q1_Button_1~4 : color, shape, correctOrder (정답 순서: 노랑 사각 1 → 파랑 삼각 2 → 빨강 원 3 → 보라 마름모 4)
  - Q1_Flower_1~4 : color, hintOrder (벽의 힌트 순서)
  - Q1_Indicator_1~4 : indicatorIndex (문 위 표시등)
  - Q1_Gate_Door_L / R : hinge (피벗이 경첩 위치 → Y축 회전으로 문 열기)
- Q2_Tile_1~6 (바닥 그림 타일) : pieceId, piece, correctSlot  — 피벗은 타일 바닥 중앙
- Q2_Slot_1~6 (벽 3×2 칸) : slotIndex (위줄 1~3, 아랫줄 4~6, 왼쪽부터)
- Q2_Gate_Door_L / R : 둥근 문 반쪽, hinge (피벗 = 경첩, Y축 회전)
  ※ 현재 정답은 그림이 그려진 원래 배치(타일 k → 칸 k). 퍼즐로 섞으려면 유니티에서 타일 위치만 바꾸면 됩니다.
- 표시등 재질: 꺼짐 = Q1_Indicator_Off. 켜짐 연출은 같은 이름 규칙의 Q1_Indicator_On 재질을 만들어 Emission 을 켜거나, 스크립트로 Emission 색을 바꾸면 됩니다.

## 레퍼런스 룩 재현 권장 설정 (URP)
- Directional Light: 회전 (50, -35, 0), 색 #FFE6C2, 강도 1.4, 그림자 Soft
- Lighting > Environment: Source = Gradient
  - Sky #9CC6EA, Equator #B7C79C, Ground #4A4434, Intensity 1.1
- Global Volume (Post-processing):
  - Tonemapping: Neutral
  - Bloom: Threshold 0.9, Intensity 0.7, Scatter 0.6  ← 횃불 불꽃 글로우
  - Color Adjustments: Post Exposure 0.1, Contrast 10, Saturation 15
  - (선택) Ambient Occlusion(SSAO) Renderer Feature: Intensity 0.6 — 바위 틈·타일 사이 음영
- 재질 손볼 것:
  - 잎 재질(EN14_Folded_Leaf, Leaf 계열): Render Face = Both
  - 불꽃 재질(EN15_Fire_*): Surface Type = Transparent(Orange), Emission 켜짐 확인
  - 물(EN15_River_Surface): Smoothness 0.9 이상. 프로젝트에 물 셰이더가 있으면 교체 권장
  - 폭포(EN15_Cascade_Flow): 흐르는 느낌이 필요하면 UV 스크롤 셰이더로 교체

## 성능 메모 (PC 기준)
- 화면 전체 삼각형: 입구 약 4.0M, 퀘스트1 약 1.2M, 퀘스트2 약 0.9M (LOD0 기준). LOD Group 적용 후 크게 줄어듭니다.
- 많이 반복되는 메시(관목 1,467개, 바위 약 1,100개)는 공유 메시이므로 재질에서 Enable GPU Instancing 을 켜면 좋습니다.
- 라이트맵을 굽는다면 모델 Import Settings 에서 Generate Lightmap UVs 를 켜세요.

## 알려진 한계
- 레퍼런스 이미지는 원근이 섞인 컨셉 아트라 픽셀 단위로 똑같지는 않습니다.
- 퍼즐 동작(버튼 → 표시등 → 문 열림) 로직은 포함되어 있지 않고, 데이터만 붙어 있습니다.
- 물/폭포는 정적 메시 + 텍스처입니다 (움직이는 셰이더는 유니티 쪽에서).

## EN22 변경 (2026-11-14)
- 공용 바위 EN14_Authored_Rock_0~5 → 둥근 사각 바위로 교체 (162면, 윗면 이끼 슬롯 유지)
- T_Sandstone_0~4_BaseColor 교체 (따뜻한 사암색). 이전 텍스처는 Textures/_backup_EN21/
- 불꽃 재질 밝기·채도 상향 (Alpha 1.0 = 불투명). Unity에서 Opaque + Emission 으로 둬도 됨
- 빈 땅·물가 채우기: EN22_Density_Fill / Q1_Density_Fill / Q2_Density_Fill (관목·바위섬·꽃·고사리, 공유 메시)
- Q1/Q2 기둥·벽 덩굴(EN22_Ivy_*), 난간 옆 꽃(EN22_Rail_Flowers_*), 입구 작은 폭포 EN22_Small_Cascade + 뒤 바위턱
- 이전 FBX: Models/_backup_EN21/

## 퀘스트3 퍼즐 데이터 (EN23, 2026-11-16)
- Q3_Pressure_Plate : role=pressure_plate, plateId=1, pressDepth=0.08 (피벗 = 판 바닥 중앙, 눌리면 아래로 0.08m)
- Q3_Lever_1_Blue / Q3_Lever_2_Red : role=lever, leverId, color(blue/red), leverAxis=X, offAngle=-28, onAngle=28 (피벗 = 경첩). 받침 Q3_LeverBase_1/2 는 role=lever_base
- Q3_Gate_Door_L / R : role=gate_door_leaf, hinge (Q1과 같은 문짝)
- Q3_Number_Plaque : sectionNumber=3
- Q3_SOCKET_NEXT_BRIDGE (Empty) : 다음 구역(전투다리) 연결점
- 콜라이더: COL_Q3_Walk, COL_Q3_Walk_Stairs(경사로), COL_Q3_Railings, COL_Q3_Props
- 새 텍스처: T_Q3_Plate_BaseColor/Normal, T_Q3_Teal_Inlay_BaseColor(청록 테두리, 약한 발광), T_Q3_Knob_Blue/Red_BaseColor
- ※ 레버 각도는 Blender 로컬 X축 기준. 유니티에서 축 방향이 반대로 보이면 부호만 바꾸세요.
- Quest2.fbx 다시 내보냄 (퀘스트3 둑길과 겹친 Q2 채우기 바위·관목 4개 제외). 이전본 Models/_backup_EN22/

## 경로 점검 (2026-11-16, EN23)
- 입구 시작점 → Q1 → Q2 → Q3 출구 소켓까지 콜라이더 기준으로 끊김 없이 걸어갈 수 있음을 확인 (격자 0.4m 검사).
- 고친 것: Q2 입구 계단 위 바위·관목 17개 숨김 + 빈 바닥 타일/콜라이더 보충(Q2_Entry_Gap_*, COL_Q2_Walk_Entry), Q2 문 자리를 막던 벽 콜라이더를 문 양쪽으로 나눔 + 문턱 바닥 틈 보충(COL_Q2_Walk_Gate), Q3 바닥·풀밭·기반·콜라이더와 입구 난간 기둥(EN16_Rail_Posts)의 뒤집힌 면 방향 수정(유니티에서 투명/통과되던 문제).
- ⚠️ 입구길 계단은 한 칸 0.30~0.31m → CharacterController Step Offset 0.35 권장. Q1~Q3 계단은 0.21m.
- 문짝(Q1/Q2/Q3_Gate_Door_*)에는 콜라이더가 없음 → 닫힌 상태를 막으려면 유니티에서 문짝에 BoxCollider 추가.

## EN24 변경 (2026-11-16)
- 입구길: 레퍼런스처럼 물길 2곳 추가 (EN24_Stream_P1 = 위쪽 폭포 아래 웅덩이 → 길 사이, EN24_Stream_P2 = 오른쪽 계단 옆 → 큰 폭포로 이어짐). 수면 + 바위 바닥 + 둑 바위·관목 + 연잎. 물길 자리에 있던 관목·바위·나무 24개는 숨김(en24_stream_hidden).
- 퀘스트3: 문 옆 거목 2그루 제거 → 뿌리(Q3_Gate_Roots)가 문 기둥 옆에서 부채꼴로 퍼져 광장 바닥까지 흘러내림 + 뿌리 위 덩굴(Q3_Root_Ivy_*), 뒤 바위(Q3_Gate_Root_Rock_*). 위 광장·레버가 가리지 않음.
- 뿌리는 장식(콜라이더 없음). 바닥 일부를 덮으니 필요하면 유니티에서 뿌리 끝부분에 낮은 콜라이더 추가.
- 이전 FBX: Models/_backup_EN23b/

## EN25 변경 (2026-11-17)
- 퀘스트3 위 광장(레버 쪽)을 1.68m(계단 8단) 높임 — 레퍼런스처럼 문 뒤가 한 단 높은 테라스. 문을 지나면 바로 8단 계단(폭 6m)을 올라감. 레버는 1m 뒤로, 출구 계단·착지도 같이 올라감.
- Q3_SOCKET_NEXT_BRIDGE 높이 9.5 → 11.18.
- 문짝 바로 뒤가 계단 시작(문턱 1.3m)이라, 유니티에서 문을 안쪽으로 여는 연출이면 계단과 겹칠 수 있음 → 바깥쪽(아래 광장 쪽)으로 열거나 위로 들어 올리는 연출 권장.
- 이전 FBX: Models/_backup_EN24/

## 퀘스트4 퍼즐 데이터 (EN26, 2026-11-17)
- Q4_Stump_1_BL / 2_BR / 3_FL / 4_FR : role=stump, stumpId, stumpPos, facingDeg. 속 빈 통나무(양쪽 끝 뚫림, 안쪽 높이 약 2.5m) — 안으로 걸어 들어갈 수 있음. 콜라이더 COL_Q4_Stumps 는 벽·천장만.
- Q4_Dais : role=dais (가운데 둥근 석단). Q4_Pedestal_1~3 : role=orb_pedestal, orbId. Q4_Orb_1~3 : role=orb, orbId, color=red (왼쪽부터 1,2,3). 구슬 재질은 약한 발광.
- Q4_Gate_Door_L / R : role=gate_door_leaf, hinge (Q1 문 재사용, -6.9° 회전). Q4_Number_Plaque : sectionNumber=4.
- Q4_SOCKET_NEXT_BRIDGE (Empty) : 전투다리 연결점 (문 밖 착지 끝, 높이 12.86).
- 콜라이더: COL_Q4_Walk, COL_Q4_Walk_Stairs, COL_Q4_Railings, COL_Q4_Props, COL_Q4_Stumps.
- 퀘스트 순서: 퀘스트3 → 퀘스트4 → 전투다리. Q3 출구 Empty 이름이 Q3_SOCKET_NEXT_Q4 로 바뀜 → Quest3.fbx 다시 내보냄 (퀘스트4와 겹친 Q3 나무·바위·채우기 20개 제외). 이전본 Models/_backup_EN25/

## 전투다리 데이터 (EN27, 2026-11-17)
- 퀘스트4 문 밖 → 짧은 길(오른쪽으로 꺾임) → 착지 → 계단 4단 → 다리 위(높이 13.7, 폭 7m, 길이 46m, 아치 5개) → 계단 4단 → 끝 착지(14.54).
- BR_Medallion_1 / 2 : bb_role=battle_marker, markerId 1(앞쪽)·2(뒤쪽) — 전투 시작 지점·스폰 위치용. 피벗 = 문양 중심.
- BR_Warning_Sign : bb_role=warning_sign (다리 초입 노란 삼각형).
- BR_SOCKET_END (Empty) : 맵 끝 (다음 구역이 생기면 여기서 이어 붙이기).
- 콜라이더: COL_BR_Walk, COL_BR_Walk_Stairs(경사로), COL_BR_Railings, COL_BR_Props(횃불). 다리 바깥으로 떨어지는 건 난간이 막음.
- 횃불 28개(POINT) — 다리 위가 촘촘해서 라이트가 많음. 성능이 부족하면 하나 건너 하나씩 라이트만 끄기 권장.
- Quest4.fbx 다시 내보냄 (다리 진입로와 겹친 Q4 바위·식생 22개 제외). 이전본 Models/_backup_EN26/

## EN28 분위기 정리 (전 구역, FBX 6개 모두 다시 내보냄)
- 바위 윗면 식생 약 1,930개 (구역별 컬렉션 *_Polish_Greenery, 공유 관목·꽃·고사리 메시 → GPU Instancing 권장).
- 나무 97그루 수관에 잎 뭉치 679개 (EN28_Canopy_Clump, 재질 EN15_Palmate_Leaf → Render Face = Both).
- Q2 뒷벽: 돌 블록 사이에 줄눈(Q2_Back_Wall_Grout), 이끼 낀 블록·어두운 블록 재질 섞음 (T_Wall_*).
- Q4 그루터기: 나무껍질 텍스처 + 노멀(T_Stump_Bark_*), 안쪽 나이테(T_Stump_Inner), 뿌리 1.45배 굵게.
- 전투다리: 아치 5개 안쪽에 작은 등 10개 + POINT 라이트 5개 (강도 30).
- 이전 FBX: Models/_backup_EN27/

## 메두사 신전 (EN29, 2026-11-17)
- 원래 맵 원점에 있던 옛 신전 단지(메두사 문 + 아레나 + 퍼즐 방)를 전투다리 끝으로 옮겨 붙임. 루트 오브젝트 MED_Temple_Root 아래에 전부 들어 있음.
- 흐름: 다리 끝 착지 → 3m 연결 길 → 신전 진입 다리 → 포르티코 → 메두사 문(Medusa entrance door LEFT/RIGHT, med_role=gate_door_leaf, hinge) → 아레나.
- 콜라이더: COL_MED_Walk(신전 바닥), COL_MED_Walk_Link(연결 길), COL_MED_Walls(벽·기둥 박스, 연결 길 옆막이). 문짝에는 콜라이더 없음 → 닫힌 문을 막으려면 BoxCollider 추가.
- 지붕(20_Roofs_Toggle_For_Gameplay에서 온 오브젝트)은 FBX에 포함. 탑다운 시점에서 실내를 보려면 지붕 오브젝트를 끄세요.
- ⚠️ 옛 신전 재질 31개(Limestone_00~05, Exterior fractured rock, Ivy_Green, Aged_Bronze, Puzzle_* 등)는 이미지 텍스처가 없는 절차 재질이라 유니티에서 단색으로 보일 수 있음.
- ⚠️ 파일이 큼(89MB, 약 6,900개). Static + GPU Instancing 권장. 신전 안의 SPOT/AREA 조명은 빠져 있고 POINT(등불)만 들어 있음.
- BattleBridge.fbx 다시 내보냄 (신전과 겹친 다리 쪽 바위·식생 27개 제외).

## 최적화 (Unity 6 / URP 17, 2026-11-17) — 오브젝트는 하나도 바꾸지 않음
대상 프로젝트 예: `Mouse_Game/game_project_Mouse` (Unity 6000.3.11f1, URP 17.3, PC 렌더러 Forward+). 스크립트는 이 버전의 컴파일러로 에디터용·빌드용 모두 컴파일 확인(에러 0).

### 순서
1. 이 `ForestTemple` 폴더를 `Assets/` 안에 복사 → 가져오기 끝날 때까지 기다림 (MedusaTemple.fbx가 89MB라 몇 분 걸림).
2. **Tools > Forest Temple > 1. Apply Recommended Project Settings** (확인창 뜸)
   - Prebake Collision Meshes ON (메시 Read/Write를 꺼도 빌드에서 MeshCollider가 동작하게)
   - Incremental GC ON, 텍스처 Mipmap Streaming ON (예산 1024MB, 모든 품질 단계)
   - URP: SRP Batcher ON, HDR ON, **그림자 거리 최소 150m** (기존 50m는 내려다보는 카메라에서 그림자가 안 보임)
3. 빈 씬(또는 게임 씬)에 FBX 7개(LODs 제외)를 (0,0,0)에 배치.
4. **Tools > Forest Temple > Build LOD Groups In Open Scene** (관목·나무·꽃·고사리·횃불 LOD)
5. **Tools > Forest Temple > 2. Optimize Open Scene (no object changes)**
   - 움직이지 않는 것: Occluder/Occludee/Reflection Probe Static. 메시를 7개 이하가 쓰는 것만 Batching Static (반복 식생은 GPU Instancing/SRP Batcher로 그림)
   - 퍼즐 조각(버튼·문짝·레버·압력판·구슬·바닥 그림 타일, CTRL_*)은 Static 안 함 → 스크립트로 움직일 수 있음
   - 작은 꽃·연잎 그림자 끔, 횃불 라이트 그림자 끔
   - Lightmap(Contribute GI)은 켜지 않음 → 굽기 없이 바로 실행
6. (씬에 조명이 없으면) **3. Create Recommended Lighting + Post** → 태양, Trilight 환경광, 글로벌 볼륨(Neutral 톤매핑·Bloom·색 보정), 카메라 Post Processing ON. 새 오브젝트만 추가.
7. **4. Scene Report** 로 렌더러·삼각형·재질·라이트 수 확인.
8. 씬 저장 → 빌드.
9. (선택) 프레임이 부족하면 **5. (Optional) Enable GPU Resident Drawer** — 반복 식생 수천 개를 GPU로 그림. 프로젝트 전체 설정이라 씬이 정상 동작한 뒤에 켜기.

### 가져오기 규칙 (자동, Editor/ForestTempleImport.cs)
- 메시: Read/Write OFF(메모리 절반), 압축 OFF(타일 사이 틈 방지), 정점/폴리곤 순서 최적화, 라이트맵 UV 생성 안 함, 애니메이션·카메라·블렌드셰이프 안 가져옴.
- 텍스처: 압축, 최대 2048, 밉맵 + 스트리밍, 노멀맵 자동 지정.
- 재질: GPU Instancing ON, 잎·꽃·덩굴·연잎은 Render Face = Both(블렌더에서 한 장짜리 면), 불꽃·등불·빨간 구슬·청록 테두리·금색 문양은 발광, 물은 Smoothness 0.9. 이미 만들어진 재질에는 **Re-apply Material Rules** 메뉴로 다시 적용.

### 주의
- MeshCollider는 씬에 배치된 상태로 빌드해야 함(Read/Write OFF + Prebake). 런타임에 FBX 프리팹을 Instantiate해서 콜라이더를 쓸 거면 해당 FBX만 Model Import Settings에서 Read/Write를 켜기.
- 이 프로젝트의 Mobile 품질 단계는 Forward 렌더러(오브젝트당 라이트 제한)라 횃불이 많은 곳에서 일부 라이트가 빠질 수 있음 → PC 빌드는 PC 품질 단계(Forward+) 사용.
- 옛 신전(MedusaTemple) 재질 31개는 텍스처 없는 단색 재질로 들어옴(블렌더 절차 재질).
- 예전 백업 FBX·스크립트는 가져오기 속도 때문에 `output/unity/ForestTemple_backups/`로 옮김(375MB). Assets에 넣지 말 것.
