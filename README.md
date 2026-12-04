# AI Usage Widget

AI 구독의 남은 사용량과 공개 초기화 소식을 표시하는 Windows 데스크톱 위젯입니다. Codex, Claude Code, Antigravity 등 연결된 계정의 한도를 카드와 알림 영역 아이콘에서 확인할 수 있습니다.

![AI Usage Widget 예시 데이터 미리보기](docs/preview.png)

## 빌드와 실행

Windows에서 .NET Framework 4.8을 사용합니다. 프로젝트 루트의 PowerShell에서 다음 명령을 실행합니다.

```powershell
.\Build.ps1
```

빌드하면 `dist\UsageWidget.exe`와 실행에 필요한 파일이 생성됩니다. 웹 계정 연결에는 WebView2 Runtime을 사용합니다.

## 계정과 로컬 데이터

각 사용자는 자신의 서비스 계정으로 로그인합니다. 위젯 설정, 사용량 캐시, 연결 정보, 웹 로그인 프로필은 `%LOCALAPPDATA%\PersonalUsageWidget`에 저장됩니다.

공개 변경 사항을 커밋하기 전에는 `git diff --cached`로 변경분을 확인합니다. 미리보기에는 예시 데이터를 사용합니다. `.gitignore`는 빌드 산출물과 알려진 로컬 데이터 파일을 제외합니다.

## 공개 리셋 소식의 출처

위젯의 공개 소식은 서비스별 공지 기록을 읽고 원문 링크를 제공합니다. [Codex Reset](https://codex-reset.com/developers) · [Claude Resets](https://claude-resets.com/) · [AGY Resets](https://agyresets.com/api/docs) · [DidReset](https://didreset.com/api-docs)
