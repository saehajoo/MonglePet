# GitHub 앱 업데이트 Windows 인계

2026-12-12 · D-141 · Windows 구현 전

## 목표와 현재 경계

macOS는 Sparkle 2로 시작 시 확인, 일반 설정 수동 확인, 사용자 승인 후 내려받기·검증·교체·재시작을 구현했다. 로컬 시험 사본으로 교체를 확인했다. GitHub 실배포 간 업데이트는 아직 검증하지 않았다. Windows 1.10.0.25 Preview는 기존 수동 설치 방식이다. Windows PC에서 `apps/windows/AGENTS.md`, `apps/windows/distribution/README.md`, `AGENTS/project/TESTING.md`와 이 문서를 읽고 별도 작업 계획을 작성한다.

## 공통 동작

- 펫을 먼저 복원하고 마지막 조회 후 24시간이 지났을 때 비동기로 확인한다. 실행 중 하루 간격으로 확인하고 잠자기 복귀·중복 실행·트레이 시작에서 요청이 중복되지 않게 한다. 자동 확인은 기본 켜짐이며 끌 수 있다. 끈 상태에서도 일반 설정에서 즉시 확인한다.
- 앱 정보 옆에 자동 확인, 마지막 확인 시각, 지금 확인, 오류와 다시 시도를 표시한다. 업데이트가 없을 때 자동 확인은 조용히 끝낸다. 백그라운드에서는 트레이에 새 버전을 표시하고 사용자 작업을 가로채지 않는다.
- 새 버전·현재 버전·변경사항과 설치/나중에/건너뛰기, 다운로드 진행·취소, 설치 및 재시작을 제공한다. 수동 확인에서는 건너뛴 버전도 다시 보여준다. 새 버전이 필요한 펫 가져오기는 계속 차단하고 업데이트 후 다시 시도한다.
- 자동 다운로드와 무인 교체는 하지 않는다. GitHub에 공개 파일만 요청한다. 계정·토큰·장치 ID·활동·펫·설정은 전송하지 않는다. 설정은 기기별로 저장하며 펫 패키지와 schema-v17에 넣지 않는다.
- 플랫폼과 배포 채널을 섞지 않는다. GitHub의 latest API는 Preview를 제외한다. macOS는 `updates/macos/appcast.xml`의 서명된 한 항목을 사용한다. Windows는 아래 전용 파일을 별도로 구현한다.

## Windows Preview 계약 제안

고정 주소는 `https://raw.githubusercontent.com/saehajoo/MonglePet/main/updates/windows/latest.json`으로 한다. 아직 게시되지 않은 경로다. 한 파일에 서명과 원문을 함께 넣어 부분 갱신을 막는다. 외부 JSON은 `payload`와 `signature` 두 Base64 필드로 구성한다. Windows 전용 공개 키를 앱에 고정하고 디코딩한 UTF-8 원본 바이트의 서명을 먼저 확인한다. 예를 들어 .NET ECDSA P-256/SHA-256, IEEE P1363 고정 길이 서명을 사용한다. macOS 서명 키를 재사용하지 않는다. 아래는 payload 예시로 실제 업데이트에 사용할 수 없다.

```json
{
  "schema": 1,
  "platform": "windows",
  "channel": "preview",
  "architecture": "x64",
  "version": "1.11.0.26",
  "minimumBuild": 26200,
  "tag": "windows-v1.11.0-preview.1",
  "file": "MonglePet-Windows-1.11.0.26-x64-Setup.exe",
  "bytes": 12345678,
  "sha256": "<64자리 hex>",
  "notes": "변경사항 일반 텍스트"
}
```

1. Core에서 서명 검증 후 지원 schema, OS·아키텍처·채널, 숫자 4자리 Version과 증가한 빌드 번호, 태그·파일명 일치를 판정한다. 패키지 호환 버전은 종전처럼 세 자리다. URL은 고정 GitHub 저장소와 검증한 태그·파일명으로만 조립한다.
2. Shell에서 `App.xaml.cs`의 OnLaunched 이후, `MainPage.xaml(.cs)`의 AppVersionText 근처, 기존 트레이와 가져오기 업데이트 버튼에 같은 서비스를 연결한다. HttpClient 타임아웃·중복 방지·취소·응답 상한·HTTPS와 GitHub 자산 리디렉션 검증을 둔다.
3. 사용자 전용 임시 경로에 새 파일로 받고 크기·SHA-256을 검증한다. 서명 배포로 전환할 때 Authenticode와 예상 게시자도 검증한다. 실패하면 실행하지 않고 임시 파일만 정리한다. Preview에서 OS 보안 경고를 우회하지 않는다.
4. 편집과 가져오기·내보내기, 저장 실패를 먼저 해소한다. 검증한 EXE를 사용자 승인 후 일반 모드로 실행한다. 현재 `apps/windows/installer/MonglePet.iss`의 고정 AppId, PrepareToInstall → MonglePet.Quit.1 정상 종료 대기, [Run] postinstall 실행 선택을 유지한다. skipifsilent이므로 무인 실행 시 재시작을 가정하지 않는다. 설치 취소·종료 실패 시 강제 종료하지 않는다.
5. 기존 설치 경로와 %LOCALAPPDATA%\MonglePet 보존, 로그인 시작 등록·펫 라이브러리 복원 및 새 프로세스의 실제 버전을 확인한다. packaged MSIX는 이 EXE 경로에서 제외하고 D-074의 App Installer 채널과 구분한다.
6. 설치기 게시와 원격 바이트 검증 후 서명한 latest.json을 마지막에 교체한다. macOS 전용 워크플로는 Windows 태그를 무시한다. Windows 자동화는 별도로 추가한다. 개인 키는 저장소·릴리스·로그에 남기지 않는다.

## 필수 QA

- 동일/낮은 버전, 1.9 → 1.10, 같은 마케팅 버전의 높은 빌드, 다른 플랫폼·채널, 지원하지 않는 OS, 누락된 필드와 잘못된 서명을 fixture로 검증한다.
- 자동 확인 OFF·재시작, 수동 확인, 네트워크 단절·404·시간 초과·중복 클릭, 변조·잘린 EXE, 다운로드 취소·재시도를 검증한다.
- 별도 Windows 계정에서 실제 이전 EXE → 새 EXE 업데이트, 편집 중 보류·저장 실패, 설치 취소, 1회 재시작, 사용자 데이터 및 트레이·로그인 실행 보존, 업데이트 후 재조회까지 확인한다.
- 두 플랫폼의 실제 검증 전까지 `PLATFORM_PARITY.md`에서 동등 완료로 표시하지 않는다.
