# 상담실 소품

Unity에서 바로 쓰는 FBX는 `Assets/1_Core/Resources/ClinicProps`에, 공유 URP Lit 재질과 텍스처는 `Assets/1_Core/Art/ClinicProps`에 있다. 게임을 실행할 때 Blender를 설치하거나 아래 명령을 실행할 필요는 없다.

## 수정할 위치

| 파일 | 담당 |
| --- | --- |
| `desk.py` | 커피잔과 받침, 두 규격의 디스켓, 말린 신문과 펼친 신문 |
| `gifts.py` | `ClinicPropShape`의 비품과 문구류 10종 |
| `field.py` | `ClinicItemShape`의 통근증, 열쇠, 드라이버와 분리한 부품 |
| `geometry.py` | 공통 메시, UV, Blender 재질 |
| `surfaces.py`, `textures.py` | 재질 색과 광택, 반복 표면 무늬와 노멀 맵 |
| `press.py` | 신문 뒷면과 말린 신문에 인쇄하는 고정 지면 |
| `build.py`, `unity.py` | FBX 목록과 내보내기, 재질 연결 및 Unity 임포트 설정 |

모델 좌표의 단위는 mm다. Blender에서 +X는 오른쪽, +Y는 지면 위쪽, +Z는 인쇄면의 바깥쪽이다. `PivotUp`과 `PivotBack`은 원점에서 각각 100mm 떨어진 기준점이다. `ClinicPropModels`에서 이 두 점으로 Unity의 +Y와 +Z 방향 및 실제 크기를 맞춘다. 콜라이더와 저장 ID는 기존 아이템이 관리한다.

- 프로필에 직접 지정한 프리팹이 우선한다. 기본 모델 이름은 해당 모양의 열거형 이름과 일치시킨다.
- 신문 앞면의 날짜와 기사, 디스크 이름, 프로필 문구는 게임에서 인쇄한다. 신문 펼침면은 인쇄 캔버스 높이 2.5mm 아래에 둔다.
- `Saucer_`는 손님이 잔을 들 때 제외하는 부분이다. `Tea_`가 액체 표면의 중심을 제공한다. 손잡이가 한쪽으로 튀어나와도 입술이 잔 가장자리에 맞도록 이 중심을 사용한다.
- `Coffee.png`와 `Newsprint.png`는 저장소에 포함된 원화다. 두 원화를 제외한 나머지 텍스처를 아래 명령으로 다시 생성할 수 있다.

## 다시 만들기

저장소 루트에서 실행한다. 작업에 사용한 버전은 Blender 4.3.2다. 고정 지면은 Linux의 Inkscape와 Fontconfig, 프로젝트의 나눔명조와 Liberation Serif를 사용한다. 재질과 모델만 수정했다면 앞의 두 명령은 생략한다.

```sh
python3 Tools/ClinicProps/press.py
blender -b --factory-startup --python-exit-code 1 -P Tools/ClinicProps/textures.py
blender -b --factory-startup --python-exit-code 1 -P Tools/ClinicProps/build.py
blender -b --factory-startup --python-exit-code 1 -P Tools/ClinicProps/verify.py
```

`build.py`는 생성된 FBX와 재질, 임포트 설정을 덮어쓴다. 재질 속성을 바꾸려면 `surfaces.py`에서 수정한다. `verify.py`는 내보낸 FBX를 다시 읽어서 기준점, 크기, UV와 재질 참조를 검사한다. Unity의 Edit Mode에서 `ClinicPropModelTests`와 `ClinicItemPresentationTests`로 실제 임포트 결과와 상호작용을 확인할 수 있다.

## 검토용 파일

```sh
blender -b --factory-startup --python-exit-code 1 -P Tools/ClinicProps/catalog.py -- /tmp/ClinicProps.blend
blender -b --factory-startup --python-exit-code 1 -P Tools/ClinicProps/studio.py -- /tmp/clinic-preview 48 1440
```

첫 명령은 텍스처를 내장한 Blender 파일을 만든다. 두 번째 명령의 마지막 두 숫자는 샘플 수와 출력 폭이다. 원하는 장면만 렌더할 때는 숫자 뒤에 `Desk`, `Gifts`, `Field`, `Porcelain`, `Press`, `Stationery`, `Edges` 중 원하는 이름을 적는다. 스튜디오의 라벨 예시는 렌더에만 사용한다.
