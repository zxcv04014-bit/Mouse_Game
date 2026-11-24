# Cerberus Boss Room (팀원 FinalBoss_ChainCathedral, 0.6배) — Unity 넣는 방법

## 들어있는 것
- `Models/` FBX 8개
  - CB_PB_Interior: 보스 전 성 내부
  - CB_PB_Roofs: 성 지붕
  - CB_Castle_Exterior: 성 외벽
  - CB_Arena: 원형 아레나
  - CB_Arena_Ceiling: 아레나 돔 천장
  - CB_Guardians: 석상 6개, LOD 3단계
  - CB_Interactive: 보스 문 2짝, 막아 둔 문 4개
  - CB_Colliders: 충돌체와 집결 구역
- `Textures/` 15장 (케르베로스 문장·문 텍스처 포함)
- `CerberusBossRoom_Materials.json`: Blender 재질 값(색, 거칠기, 발광). 메뉴 3이 Unity 재질에 넣어요.
- `CerberusBossRoom_Placement.json`: 스폰·보스 위치·조명 (Unity 좌표)
- `Editor/CerberusBossRoomImport.cs`: 가져오기 규칙과 메뉴
- `Scripts/CerberusBossGatherDoor.cs`: 3명이 보스 문 앞에 모이면 문이 열리는 스크립트 (Netcode, 서버가 판정)

## 순서
1. 이 폴더(`CerberusBossRoom`)를 통째로 팀 프로젝트 `Assets/` 아래에 복사하고, 가져오기가 끝날 때까지 기다려요.
2. Tools → Cerberus Boss Room → **1. Build Boss Room Scene** 을 실행하면 `Assets/Scenes/CerberusBossRoom.unity` 가 만들어지고 빌드 목록에 추가돼요. 이어서 File → Save Project 를 눌러 빌드 목록을 저장해요.
3. Tools → Cerberus Boss Room → **2. Scene Report** 로 확인해요. 정상이면 스폰 3개, gather doors 1개가 나와요.
4. 회랑 연결: `CerberusApproach` 씬을 열고 Tools → Cerberus Approach → **6. Add or Update Exit To Boss Room** 을 실행한 뒤 씬을 저장해요.
   - 케르베로스 문이 열린 뒤 3명이 문 너머에 모이면 보스방으로 넘어가요.
5. Play(Host) 테스트: 성 입구에서 시작해요. 홀 계단을 올라 보스 문 앞(노란 상자)에 모두 서면 1초 뒤 문이 열리고, 그 너머가 아레나예요.
   - 혼자 테스트할 때는 Host 한 명만 있으면 바로 열려요.
   - `CerberusBossGatherDoor` 컴포넌트 메뉴의 "Test: open now" 로 문을 바로 열 수도 있어요.

## 참고
- 퀘스트 방 3개(무기고·도서관·종탑)와 성 정문은 닫힌 나무문과 충돌체로 막혀 있어요. 모델은 남아 있어서 나중에 퀘스트를 살릴 수 있어요.
- 보스 위치: `Gameplay/Marker_Boss_Spawn` (아레나 북쪽 단 앞).
- 성 밖은 어두운 배경색과 안개로 처리했어요. 배경 절벽은 지웠어요.
- 삼각형은 LOD0 기준 약 220만 개예요. 무거우면 Window → Rendering → Occlusion Culling 에서 Bake 하세요. 정적 오브젝트는 이미 Occluder/Occludee로 표시돼 있어요.
- 기존 팀 코드는 바꾸지 않았어요. 회랑 쪽은 우리 파일 2개(`CerberusSceneExit.cs`, `CerberusApproachImport.cs`)에 기능만 추가했어요.
