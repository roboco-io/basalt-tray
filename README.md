# Basalt Tray

로컬 LLM 추론 서버 **Basalt**의 상태와 PC 자원 사용량을 Windows 작업 표시줄 트레이에 보여 주는 작은 앱입니다. Basalt 개발자와 관계없는 비공식 도구입니다.

*An unofficial Windows tray app that shows the status of a local Basalt LLM server along with CPU, RAM, GPU and VRAM usage. The UI is in Korean.*

![상태 창과 상태별 아이콘](docs/screenshot.png)

위는 아이콘을 눌렀을 때 뜨는 상태 창이고, 아래는 상태별 아이콘(꺼짐, 켜는 중, 준비됨, 작업 중, 응답 없음)입니다.

## 기능

- 아이콘의 막대 3개는 왼쪽부터 CPU, 메모리, GPU 사용률이고 아래 줄 색은 Basalt 상태입니다.
- 왼쪽 클릭: 생성 속도, 메모리, GPU 온도와 전력, VRAM, 컨텍스트 사용량
- 오른쪽 클릭: Basalt 켜기와 끄기, 기록 폴더 열기(설정했을 때만 표시)
- 켜고 끄는 동안에는 버튼과 메뉴가 잠겨 명령이 겹치지 않습니다. 60초 안에 끝나지 않으면 잠금이 풀리고, 켜지거나 꺼지지 않았을 때는 알림이 뜹니다
- 여유 메모리가 2.5GB보다 적으면 주황색으로 알립니다. Basalt는 여유 메모리가 2GB보다 적으면 요청을 중단합니다.

## 필요한 것

- Windows 10 또는 11(64비트). 빌드와 실행에 Windows에 들어 있는 .NET Framework 4만 쓰므로 따로 설치할 것이 없습니다.
- GPU 정보는 NVIDIA 그래픽카드의 첫 번째 장치만 표시합니다.
- Windows 11, Basalt 0.11.0, RTX 5060 Ti에서만 확인했습니다.

## 설치

1. 저장소를 받고 `build.cmd`를 실행하면 `BasaltTray.exe`가 만들어집니다.
2. `BasaltTray.exe`를 실행합니다. 설정 파일이 없으면 `http://127.0.0.1:8080`을 지켜보기만 합니다.
3. 로그인할 때 자동으로 켜려면 `shell:startup` 폴더에 바로가기를 넣습니다.

## 설정

`BasaltTray.example.json`을 `BasaltTray.json`으로 복사해 실행 파일 옆에 두고 고친 뒤, 앱을 다시 실행합니다.

| 항목 | 내용 |
|---|---|
| `url` | Basalt 주소. `/health`와 `/slots`를 2초마다 읽습니다 |
| `start`, `stop` | 켜고 끌 때 실행할 명령(`file`, `args`, `workingDirectory`). 없으면 해당 버튼을 숨깁니다 |
| `logs` | 메뉴에서 열 기록 폴더. 없으면 메뉴를 숨깁니다 |

- `start`와 `stop`은 적힌 명령을 그대로 실행하므로, 믿을 수 없는 설정 파일은 쓰지 마세요.
- 예시의 `stop`은 실행 중인 `basalt.exe`를 **모두** 강제로 끝냅니다. 여러 개를 띄운다면 바꾸세요.
- 이 PC에서 실행 중인 `basalt.exe`를 기준으로 상태를 판단합니다. 원격 서버나 WSL의 Basalt는 꺼짐으로 표시됩니다.
- 서버는 켜져 있는데 "켜는 중"에서 바뀌지 않으면 `url`의 포트를 확인하세요.

자료를 외부로 보내지 않으며, 설정한 `url`에만 접속합니다. 오류는 실행 파일 옆 `BasaltTray.log`에 남깁니다.

## 라이선스

[MIT](LICENSE)
