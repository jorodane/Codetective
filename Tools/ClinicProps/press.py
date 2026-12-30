"""Typeset the reverse and visible rolled edition. The open face uses the game's live articles."""

import os
import subprocess
import textwrap
from pathlib import Path
from tempfile import TemporaryDirectory

core = Path(__file__).resolve().parents[2] / "Assets/1_Core"
paper = core / "Art/ClinicProps/Textures/Daily.png"
ink = "#332e24"
svg = [
    '<svg xmlns="http://www.w3.org/2000/svg" width="2048" height="1380" font-family="NanumMyeongjo" fill="'
    + ink
    + '">'
]


def box(x, y, w, h, color=ink):
    svg.append(f'<rect x="{x}" y="{y}" width="{w}" height="{h}" fill="{color}"/>')


def line(x, y, text, size=24, bold=False, serif=False, center=False):
    svg.append(
        f'<text x="{x}" y="{y}" font-size="{size}" font-family="{"Liberation Serif" if serif else "NanumMyeongjo"}" text-anchor="{"middle" if center else "start"}" font-weight="{700 if bold else 400}">{text}</text>'
    )


def article(x, y, title, copy):
    for row in title.split("/"):
        line(x + 233, y, row, 43, True, center=True)
        y += 56
    y -= 28
    box(x, y, 466, 2)
    for row in textwrap.wrap(copy, 21, break_long_words=False):
        y += 37
        line(x + 7, y, row, 24)
    return y


box(0, 0, 2048, 1380, "#e0d3b6")
for y, h in [(36, 2), (50, 6), (229, 9), (245, 2), (1132, 4), (1317, 6), (1330, 2)]:
    box(43, y, 1962, h)
line(1024, 180, "CODETECTIVE DAILY", 121, True, True, True)
for x, t, s in [(171, "아 침 신 문", "MORNING EDITION"), (1879, "문 화 · 생 활", "ARTS AND LEISURE")]:
    line(x, 134, t, 36, True, center=True)
    line(x, 182, s, 19, True, True, True)
for x in (312, 1736):
    box(x, 76, 3, 132)
box(523, 418, 2, 478)
for x in (1024, 1525):
    box(x, 270, 2, 835)
line(526, 364, "야간 열람실, 다시 불을 켠다", 73, True, center=True)
box(49, 398, 950, 3)
article(
    46,
    468,
    "책을 빌리는 저녁",
    "시립도서관이 겨울 동안 평일 폐관 시간을 두 시간 늦춘다. 일과를 마친 뒤에도 책을 읽을 수 있게 해 달라는 시민들의 요청을 받아들인 것이다. 늦은 시간에는 동쪽 출입구를 이용하면 된다. 별관의 어린이 열람실은 종전과 같이 운영된다. 반납일이 지난 도서는 무인 반납함에 넣지 말고 창구 직원에게 직접 돌려주어야 한다.",
)
article(
    541,
    468,
    "동네 서점과 함께",
    "오래된 동네 서점의 한쪽 벽이 작은 전시실이 됐다. 이달에는 처음 책을 선물 받은 날을 기억하는 독자들의 편지가 걸린다. 꼬깃꼬깃한 공책에서 오려 낸 쪽지도 보인다. 전시 마지막 날에는 책방 주인이 직접 차를 끓인다. 집에서 다 읽은 책 한 권을 가져가면 이웃의 책과 바꾸어 갈 수 있다.",
)
# Letterpress illustration, books seen from the spines.
for i in range(18):
    x = 70 + i * 51
    y = 920 + (i * 23) % 73
    box(x, y, 45, 1106 - y)
    for yy in [y + 11, y + 18, 1074, 1087]:
        box(x + 3, yy, 39, 4, "#e0d3b6")
    box(x + 16, y + 32, 13, 24, "#e0d3b6")
article(
    1050,
    330,
    "겨울 산책길을/나란히 걷는 사람들",
    "강가 산책로에 새 나무 의자가 놓였다. 마주 보는 대신 강물을 향해 나란히 앉을 수 있는 긴 의자다. 매주 아침 이 길을 걷는 주민들이 힘을 보탰다. 다리 아래부터 버스 정류장까지 이어지는 길은 천천히 걸어서 삼십 분 남짓이다. 가로등을 고치는 동안에는 해가 지기 전에 돌아오는 편이 좋다. 출발점인 광장에서는 주말 아침마다 따뜻한 보리차를 나누어 준다.",
)
article(
    1548,
    330,
    "라디오 편성표/심야 음악실 신설",
    "밤 열한 시가 되면 작은 음악실의 문이 열린다. 청취자가 보낸 사연과 신청곡을 차례로 소개하는 시간이다. 첫 방송은 눈이 내리던 날에 얽힌 이야기로 꾸민다. 엽서에 듣고 싶은 곡명과 사연을 적어 방송국으로 보내면 된다. 주말에는 한 주간 도착한 엽서 중 미처 읽지 못한 편지를 모아 소개한다. 주파수는 평일 저녁 뉴스와 같다.",
)
for x, t, d in [
    (1281, "강변 걷기 모임", "토요일 오전 일곱 시  ·  분수 광장"),
    (1780, "한밤의 음악실", "매일 밤 열한 시  ·  중파 방송"),
]:
    box(x - 211, 949, 422, 3)
    line(x, 1016, t, 34, True, center=True)
    line(x, 1076, d, 23, center=True)
for i, (title, desc) in enumerate(
    [
        ("시계 수선", "태엽 교체  ·  시장 입구"),
        ("중고 서적", "헌책과 잡지 삽니다"),
        ("겨울 사진관", "현상과 인화 당일 완성"),
        ("하루 커피", "아침 일곱 시에 엽니다"),
    ]
):
    x = 281 + 496 * i
    line(x, 1214, title, 44, True, center=True)
    line(x, 1274, desc, 25, center=True)
    if i < 3:
        box(x + 245, 1156, 3, 132)
svg.append("</svg>")
with TemporaryDirectory() as tmp:
    conf = Path(tmp) / "fonts.conf"
    conf.write_text(
        f"<fontconfig><include>/etc/fonts/fonts.conf</include><dir>{core}/Resources</dir></fontconfig>"
    )
    subprocess.run(
        ["inkscape", "--pipe", f"--export-filename={paper}"],
        input="".join(svg).encode(),
        env=dict(os.environ, FONTCONFIG_FILE=str(conf), HOME=tmp),
        check=True,
    )
