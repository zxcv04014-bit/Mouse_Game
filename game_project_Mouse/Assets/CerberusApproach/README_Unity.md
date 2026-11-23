# Cerberus Approach — Unity 반입 안내 (URP / Unity 6000.3.11f1)

블렌더 편집 원본: `output/blender/CerberusApproach/CerberusApproach.blend` · 내보내기용 최적화본: `CerberusApproach_UnityOpt.blend`
**Unity 상태: 미검증** (스크립트는 Unity 컴파일러로 오류 0 확인, 실제 에디터 반입·플레이는 아직)

## 폴더
- `Models/` FBX 7개 — Architecture(구간 4개 병합 + 라이트 34), Q1_Archer, Q2_Hammer, Q3_Sword(LOD 0/1/2), CerberusGate, MarkersColliders, AxisCheck
- `Textures/` 52장
- `Editor/CerberusApproachImport.cs` 임포트 자동 설정 + 메뉴
- `Scripts/CerberusApproachData.cs` 퀘스트 데이터 컴포넌트
- `Unity_Placement.json` 원점 규칙·상태 전환·마커·최적화 수치

## 반입 순서
1. 이 `CerberusApproach` 폴더를 통째로 `Assets/`에 복사 (폴더 이름 유지 — 자동 설정이 이 이름으로 동작).
2. 컴파일·임포트가 끝나면 `Assets/CerberusApproach/Models` 우클릭 → **Reimport** 한 번 (스크립트 규칙이 적용된 상태로 다시 가져옴).
3. `AxisCheck.fbx`를 씬에 놓고 1m 큐브·화살표 방향 확인 후 삭제.
4. **Tools → Cerberus Approach → 1. Build Test Scene** — 새 씬 `Assets/Scenes/CerberusApproach.unity`를 만들고 모델 6개를 원점에 배치, `Spawn_Approach_01~03`에 `MouseNetworkSpawnPoint` 자동 추가, Main Camera·어두운 환경광 설정 후 저장.
5. **Tools → Cerberus Approach → 2. Scene Report** 로 렌더러·삼각형·콜라이더·트리거·LOD 수 확인.
6. (선택) Window → Rendering → Lighting 에서 Generate Lighting — 구조물에 라이트맵 UV가 자동 생성돼 있어 횃불을 굽기 좋음.

## 자동으로 처리되는 것
- `COL_*` → MeshCollider, 렌더러 제거 / `Trigger_*` → BoxCollider(Is Trigger)
- 부서진 벽·파편·잘린 덩굴은 처음에 비활성
- Static: 구조물 전체(배칭·오클루전·GI). 표적·철창·벽·덩굴·문은 움직이므로 제외
- 덩굴 LOD 전환 35% / 12% / 2%, 크로스페이드
- 재질: GPU Instancing, 불꽃·창·붉은 테두리 발광, 배너·잎 양면, 젖은 바닥 Smoothness 0.62
- 라이트: Point, 범위 8m(화로 10m), 그림자 없음, Mixed

## 퀘스트 연결 (판정 스크립트는 별도 작업) — `CerberusApproachData` 사용
| 퀘스트 | allowedWeapon | 대상 | 완료 시 |
|---|---|---|---|
| 1 | bow | ArcheryTarget_01~04 (hitsRequired 1) | Pivot_Portcullis 아래로 9.2m, COL_Portcullis 끄기 |
| 2 | hammer | ThickWall_Intact (5) | Intact 계열 끄고 Broken·DebrisPile·Chunk 켜기(파편 Rigidbody), COL_ThickWall 끄기 |
| 3 | sword | ThornVines_Seg_01~03 (2씩) | 다 끄면 ThornVines_Cut 켜기, COL_Vines 끄기 |
| 보스 | — | Trigger_BossGather 3명 | Pivot_GateLeaf_L/R 회전, COL_BossGate_Closed 끄기 |

## 알려진 한계
- 절차 재질은 512px 텍스처로 근사 → 블렌더 렌더와 색감 약간 차이.
- 라이트 34개 실시간: 성능이 부족하면 라이트맵을 굽거나 하나 건너 하나 끄기.
