# OceanDrum Interactive Ocean

오션드럼 소리와 기울기 센서를 이용해 양쪽 벽의 파도 영상을 조절하는 Unity 인터랙티브 전시 프로젝트입니다.

## 실행 환경

- Unity 6000.6.0f1
- HDRP
- Windows, USB 마이크 및 MPU6050 센서
- 양쪽 벽 출력 시 확장 디스플레이 2대와 주 모니터

## 프로젝트 열기

Git LFS로 대용량 파도 데이터를 받은 뒤 Unity Hub에서 프로젝트 폴더를 여세요. FMOD Unity 패키지는 별도로 설치해야 합니다. 원본 프로젝트는 로컬 `fmodstudio20400.tgz`를 참조합니다. 사용 권한이 있는 FMOD 패키지 경로로 `Packages/manifest.json`의 해당 항목을 수정하세요.

## 주요 조작

- P로 벽 매핑 편집, Tab으로 벽 선택, Enter로 저장
- F8로 좌우 출력 위치 교환
- F로 카메라 자유 이동, R로 초기 구도 복구
- H로 조작 패널 표시 전환
- M으로 마이크 입력 복귀

## 대용량 데이터 안내

Git LFS 전송이 중단되어 아래 대용량 데이터는 이 저장소에 아직 포함되지 않았습니다. 파도 재생에는 원본 데이터가 필요합니다.

- `Assets/OceanDrum_BreakingWave_v2.abc` (313.5 MiB)
- `Assets/Ocean_Maybe003.abc` (932.9 MiB)
- `Assets/StreamingAssets/OD2_L1_loop30s.mp4` (27.8 MiB)
- `Assets/StreamingAssets/OD2_L2_loop30s.mp4` (31.9 MiB)
- `Assets/StreamingAssets/OD2_L3_loop30s.mp4` (36.4 MiB)
- `Assets/StreamingAssets/OD2_T12_calm_to_mid_10s.mp4` (9.8 MiB)
- `Assets/StreamingAssets/OD2_T13_calm_to_strong_10s.mp4` (10.5 MiB)
- `Assets/StreamingAssets/OD2_T31_strong_to_calm_7s.mp4` (9.4 MiB)
- `Assets/StreamingAssets/OceanDrum3D/L1_foam_rg8.bytes` (31.6 MiB)
- `Assets/StreamingAssets/OceanDrum3D/L1_height_f16.bytes` (31.6 MiB)
- `Assets/StreamingAssets/OceanDrum3D/L2_foam_rg8.bytes` (31.6 MiB)
- `Assets/StreamingAssets/OceanDrum3D/L2_height_f16.bytes` (31.6 MiB)
- `Assets/StreamingAssets/OceanDrum3D/L2_ww_counts.bytes` (0.0 MiB)
- `Assets/StreamingAssets/OceanDrum3D/L2_ww_f16.bytes` (9.0 MiB)
- `Assets/StreamingAssets/OceanDrum3D/L3_foam_rg8.bytes` (31.6 MiB)
- `Assets/StreamingAssets/OceanDrum3D/L3_height_f16.bytes` (31.6 MiB)
- `Assets/StreamingAssets/OceanDrum3D/L3_ww_counts.bytes` (0.0 MiB)
- `Assets/StreamingAssets/OceanDrum3D/L3_ww_f16.bytes` (55.1 MiB)
- `Assets/StreamingAssets/OceanDrumLoop30/L1_foam_rg8.bytes` (79.1 MiB)
- `Assets/StreamingAssets/OceanDrumLoop30/L1_height_f16.bytes` (79.1 MiB)
- `Assets/StreamingAssets/OceanDrumLoop30/L2_foam_rg8.bytes` (79.1 MiB)
- `Assets/StreamingAssets/OceanDrumLoop30/L2_height_f16.bytes` (79.1 MiB)
- `Assets/StreamingAssets/OceanDrumLoop30/L2_ww_counts.bytes` (0.0 MiB)
- `Assets/StreamingAssets/OceanDrumLoop30/L2_ww_f16.bytes` (77.7 MiB)
- `Assets/StreamingAssets/OceanDrumLoop30/L3_foam_rg8.bytes` (79.1 MiB)
- `Assets/StreamingAssets/OceanDrumLoop30/L3_height_f16.bytes` (79.1 MiB)
- `Assets/StreamingAssets/OceanDrumLoop30/L3_ww_counts.bytes` (0.0 MiB)
- `Assets/StreamingAssets/OceanDrumLoop30/L3_ww_f16.bytes` (235.0 MiB)
