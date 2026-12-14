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

종료는 트레이 아이콘 우클릭 → 종료. 진단 로그는 실행 파일 옆 `pen-overlay.log`.

## 조정

`PenOverlay/Overlay.cs`의 `PenVisual` 상단 상수(펜 길이, 시점 각도, 스무딩 등).
