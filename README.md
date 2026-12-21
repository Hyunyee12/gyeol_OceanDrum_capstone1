# OceanDrum Interactive Ocean

오션드럼 소리와 기울기 센서를 이용해 양쪽 벽의 파도 영상을 조절하는 Unity 인터랙티브 전시 프로젝트입니다.

## 실행 환경

- Unity 6000.6.0f1
- HDRP
- Windows, USB 마이크 및 MPU6050 센서
- 양쪽 벽 출력 시 확장 디스플레이 2대와 주 모니터

## 프로젝트 열기

아래 복원 절차를 마친 뒤 Unity Hub에서 프로젝트 폴더를 여세요. FMOD Unity 패키지는 별도로 설치해야 합니다. 원본 프로젝트는 로컬 `fmodstudio20400.tgz`를 참조합니다. 사용 권한이 있는 FMOD 패키지 경로로 `Packages/manifest.json`의 해당 항목을 수정하세요.

## 주요 조작

- P로 벽 매핑 편집, Tab으로 벽 선택, Enter로 저장
- F8로 좌우 출력 위치 교환
- F로 카메라 자유 이동, R로 초기 구도 복구
- H로 조작 패널 표시 전환
- M으로 마이크 입력 복귀


## 대용량 파도 데이터 복원

저장소를 내려받은 뒤 프로젝트 폴더에서 Python 3으로 다음 명령을 실행하세요.

```bash
python restore_assets.py
```

LargeAssets의 조각을 원래 Assets 경로에 복원합니다. 복원 후 Unity를 여세요. 약 2.5GB의 여유 공간이 추가로 필요합니다.
