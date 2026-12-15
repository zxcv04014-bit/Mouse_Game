# 에셋 스토어 패키지 설치 안내

아래 패키지는 Unity Asset Store 약관상 원본 파일을 공유할 수 없어 저장소에 올리지 않습니다.
각자 자기 Unity 계정으로 받아 설치해 주세요.

| 패키지 | Asset Store 상품 번호 | 사용한 버전 | 설치 위치 (`Assets/`) |
|---|---|---|---|
| Stylized VFX Bundle | 340466 | 1.0 / 1.0.1 | `Vefects/` |
| Hit Effects FREE | 284613 | 1.2.0 | `Matthew Guz/` |
| Adjustable Slash VFX Pack | 373530 | 1.0 | `Adjustable Slash VFX Pack/` |

## 설치

1. Asset Store에서 패키지를 내 에셋에 추가합니다.
2. Unity에서 Window > Package Manager > My Assets를 열고 Download, Import를 누릅니다.
3. 폴더 위치와 `.meta` 파일은 바꾸지 않습니다. 원본 GUID가 유지되어야 프리팹 연결이 이어집니다.

이미 폴더를 가지고 있다면 이 변경을 pull하기 전에 `Assets` 바깥에 복사해 두세요.
pull하면 git이 세 폴더를 지웁니다. pull한 뒤 폴더와 폴더 옆 `.meta` 파일을 같은 위치에 되돌리면 됩니다.

## 설치하지 않으면 빠지는 것

- `Prefabs/NetworkMouse.prefab`: 화살 이펙트와 효과음, 타격 이펙트, 베기 이펙트
- `ForestTemple/Resources/MedusaFx/MedusaClawSlash.prefab`: 메두사 할퀴기 이펙트

세 폴더는 `.gitignore`에 등록되어 있습니다. `git add -f`로 다시 올리지 마세요.
