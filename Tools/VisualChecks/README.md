# Codetective 화면 검증

저장소 루트에서 실행한다. 결과는 Git에서 제외한 `Builds/VisualChecks`에 남는다. Linux와 Python 3.12에서 확인한 구성이다.

```bash
python3 -m venv Tools/VisualChecks/.venv
source Tools/VisualChecks/.venv/bin/activate
python3 -m pip install -r Tools/VisualChecks/requirements.txt
python3 -m unittest discover -s Tools/VisualChecks
```

마지막 명령은 합성 이미지로 캡처 판정기와 저장 경로 격리를 시험한다.

## Unity 없이 셰이더 확인

Debian 13에서 `libshaderc1`, `libgl1`, `libegl1`, `libegl-mesa0`, `libgl1-mesa-dri`를 사용한다. OpenGL 4.5와 `GL_ARB_gl_spirv`를 지원하는 EGL 드라이버가 필요하다. 아래 명령은 Mesa 소프트웨어 렌더러를 사용한다.

```bash
LIBGL_ALWAYS_SOFTWARE=1 python3 Tools/VisualChecks/shader_probe.py
```

- `shaders/results.json`과 입력 패턴, 켜지는 화면, 페이지 전환, 클리핑, 노이즈, 먼지, 메일 알림 PNG가 생긴다. 판정에 실패하면 종료 코드가 0이 아니다.
- `CrtDisplay.shader`와 `RoomAtmosphere.shader`의 정점·픽셀 코드를 읽어 shaderc로 SPIR-V를 만들고 평면에 렌더링한다. Unity의 행렬, 텍스처 샘플링, 색 변환, UI 클리핑에 쓰는 정의는 `hlsl_quad.py`에서 제공한다. ShaderLab 상태, 실제 곡면 메시, 깊이, 폰트, URP 합성은 Player에서 확인한다.
- 주사선만 분리하려고 노이즈를 끄고 흰색 입력의 **모니터 표시 높이**를 240~1080픽셀 사이 10가지로 바꾼다. 창 전체 높이와 다를 수 있다. 프리팹 기본값, 주사선 슬라이더 최댓값, 신호까지 최대로 높인 조건에서 평균 밝기와 행 간 밝기 차이, 주파수를 기록한다. 320줄을 표현할 수 없는 640픽셀 이하에서는 가짜 줄무늬가 없어야 하고 720, 900, 1080픽셀에서는 320줄이 검출돼야 한다.
- 이전 버전과 비교할 때는 두 셰이더를 별도 디렉터리에 복사하고 `--shaders 경로 --out 결과경로`로 지정한다. 메일 알림 입력은 두 경우 모두 현재 프로젝트의 `MailNoticeScreen.png`를 사용한다.

## Unity Player에서 실제 장면 확인

최초 빌드에는 활성화된 Unity 6000.3.9f1과 Linux Build Support가 필요하다. 같은 프로젝트를 열어 둔 편집기는 먼저 닫는다. 아래 명령에서 실행 파일 경로를 설치 위치에 맞춘다.

```bash
python3 Tools/VisualChecks/run_player.py --unity /path/to/Editor/Unity --out Builds/VisualChecks/first
```

검증용 빌드를 보관하면 두 번째부터는 에디터 없이 실행할 수 있다. 다른 머신으로 옮길 때는 `build` 디렉터리 전체를 복사한다. 그래픽 장치가 없으면 `--software`로 Mesa OpenGL Core를 사용한다. DISPLAY가 없으면 `xvfb`와 `xauth`가 필요하다.

```bash
python3 Tools/VisualChecks/run_player.py --player Builds/VisualChecks/first/build/Codetective.x86_64 --software
```

`VisualCheckBuild.BuildLinux`가 해당 개발 빌드에만 `CODETECTIVE_VISUAL_CHECKS`를 추가한다. 일반 배포 빌드에는 자동 진행 코드가 포함되지 않는다. 빌드에만 `-nographics`를 사용한다. Player는 그래픽 장치를 열고 1280×720 창에서 프레임이 끝난 뒤 화면을 읽는다.

실행마다 새 디렉터리가 필요하다. Player에만 임시 HOME과 XDG 경로를 전달한다. Unity의 실제 저장 폴더가 그 안에 있는지 확인한 뒤 첫 슬롯에 새 게임을 시작한다. 종료하면 임시 저장 데이터는 지우고 캡처와 로그를 보관한다.

| 순서 | 캡처 내용 |
| --- | --- |
| 01~05 | 타이틀, 슬롯 선택, 상담실, 신문을 든 모습과 회전한 모습 |
| 06~11 | 도착 알림, 첫 메일, 연결 요청, 선서, 명령 입력, 연결 종료 |
| 12~15 | 첫 손님, 전체 시점의 선택지, 상담 시점, 선택 후 반응 |
| 16~18 | 첫 임무 메일, 사건 제목, 맥기의 신고와 두 인물 단서 |

버튼의 클릭 이벤트와 입력창, 게임의 물건·상담 API를 사용한다. 타이핑 대기 시간은 건너뛴다. 실제 마우스 적중 영역, 한글 조합, 전환의 속도와 가독성은 [수동 점검 목록](../../UI_REVIEW.md)에서 확인한다.

## 결과 비교

이전에 검토한 같은 렌더러의 결과 폴더를 기준으로 지정한다. 아래 명령은 보관한 캡처만 검사한다. 새로 실행할 때도 `--baseline`을 함께 쓸 수 있다.

```bash
python3 Tools/VisualChecks/run_player.py --verify Builds/VisualChecks/second --baseline Builds/VisualChecks/first
```

`complete.txt`에 Unity 버전과 그래픽 장치가 남는다. 예외와 셰이더 오류는 `player.log`, 이미지별 수치는 `comparison.json`에서 확인한다. 캡처 누락, 크기 오류, 연속된 동일 프레임, 밝기 표준편차가 3 미만인 화면, 오류에 쓰이는 자홍색 픽셀이 0.1%를 초과하는 화면을 실패로 처리한다. 기준을 지정하면 타이틀, 슬롯, 첫 메일의 RGB 평균 절대 차이가 255 중 4를 넘을 때 4배로 강조한 차이 이미지도 저장한다. 이 수치는 초기 점검 기준이며 다른 장치의 렌더링 차이나 작은 글자 오류는 사람이 다시 살펴야 한다.
