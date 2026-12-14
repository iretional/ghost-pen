# pen-overlay

판타블렛(Wacom 등)의 펜 기울기·필압을 읽어, 모니터의 커서 위치에 가상의 펜을 오버레이로 그려 주는 Windows 앱.

## 동작 방식

- **입력**: Raw Input(`RIDEV_INPUTSINK`)으로 HID 디지타이저(usage page 0x0D) 리포트를 관찰만 한다. Wintab 컨텍스트를 열지 않으므로 그림 프로그램의 필압 입력을 가로채지 않는다.
- **와콤 전용 모드**: 와콤 드라이버가 설치되어 있으면 타블렛이 표준 HID 펜 리포트 대신 전용 리포트(page 0xFF00, report 0xDC)를 보낸다. 이 리포트를 직접 해석해 기울기·필압·호버 높이를 얻는다. 바이트 배치는 Intuos Pro(056A:03F7)에서 실측한 것이라 다른 모델은 다를 수 있다(`PenInput.ParseWacomVendor`).
- **위치**: 시스템 커서 위치(`GetCursorPos`)를 그대로 쓴다. 타블렛 매핑 설정과 항상 일치한다.
- **표시**: 투명·항상 위·클릭 통과(WS_EX_TRANSPARENT) 창이 커서를 따라다니며 펜 몸통, 그림자, 필압 링을 그린다.

## 빌드 / 실행

.NET 9 SDK 필요.

```powershell
dotnet run --project PenOverlay -c Release
```

단일 실행 파일로 만들려면(`dist/PenOverlay.exe`, .NET 9 런타임 필요. WPF를 안 쓰므로 데스크톱 런타임은 필요 없다):

```powershell
dotnet publish PenOverlay -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist
```

## 설정

실행하면 설정 창이 뜬다. 닫으면 작업 표시줄로 최소화되고 앱은 계속 실행되며, 작업 표시줄 또는 트레이 아이콘에서 다시 연다. 종료는 설정 창의 `Quit app` 버튼 또는 트레이 우클릭 → Quit.

불투명도, 펜 크기, 시점 각도, 반응 속도, 호버 높이, 신호 끊김 후 유지 시간, 그림자·필압 링 표시, 기울기 반전을 조정할 수 있고 변경 즉시 반영된다. 값은 실행 파일 옆 `settings.json`에 저장된다. 진단 로그는 같은 위치의 `pen-overlay.log`.

## 개발 노트

입력 방식의 근거, 와콤 전용 리포트 구조, 겪은 문제, 성능 측정값, 미확인 사항은 [docs/NOTES.md](docs/NOTES.md)에 정리되어 있다. 코드를 고치기 전에 먼저 읽을 것.

## 펜 모양 바꾸기

펜 모양은 앱에 들어 있는 `PenOverlay/Assets/pen.svg`입니다. 앱은 이 실루엣을 회전체로 보고 기울기에 맞춰 입체처럼 그립니다. (예전에는 실행 파일 옆의 `pen.svg`로 바꿀 수 있었지만 2026-12-14에 뺐습니다.)
