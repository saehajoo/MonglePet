# MonglePet Windows 웹 배포

## 현재 게시된 Windows 1.11.0 Preview 1

[릴리스 노트](releases/1.11.0-preview.1.md) · [빌드·설치·원격 검증](../../../AGENTS/work_plans/tasks/2026-12-12-windows-1-11-0-preview-release.md)

[GitHub Pre-release](https://github.com/saehajoo/MonglePet/releases/tag/windows-v1.11.0-preview.1)로 `1.11.0.26`을 게시했다. 원격 태그는 빌드 커밋 `d0cbef6d75ea777b2047f6b258f7b67bcd830451`을 가리킨다. 첫 권장 업데이트로 필수 하한은 0이다.

- [Windows x64 설치기](https://github.com/saehajoo/MonglePet/releases/download/windows-v1.11.0-preview.1/MonglePet-Windows-1.11.0.26-x64-Setup.exe) 65,375,945바이트, SHA-256 `FE3E0271A1A50FB0DD149B4730734BC0E4E9EDA41586B653FDDE0D5953538328`
- [체크섬](https://github.com/saehajoo/MonglePet/releases/download/windows-v1.11.0-preview.1/SHA256SUMS.txt)과 [서명된 목록](https://github.com/saehajoo/MonglePet/releases/download/windows-v1.11.0-preview.1/latest.json)을 포함해 세 자산의 원격 해시를 확인했다. 설치기 자체는 Authenticode 미서명이다.
- [게시 작업](https://github.com/saehajoo/MonglePet/actions/runs/48964779404) 성공 후 공개 목록과 설치본의 최신 판정을 검증했다. 1.10 이하에서 이번 버전으로 넘어갈 때는 직접 설치한다.

## 이전 Windows 1.10.0 Preview 1

Windows `1.10.0.25`를 Git 태그 `windows-v1.10.0-preview.1`과 GitHub Pre-release `MonglePet Windows 1.10.0 Preview 1`로 게시했다. 소스 커밋은 `687ecb8729287c1a997092ab178c09c3785b83bb`이며 원격 태그의 peeled commit과 일치한다.

- 릴리스: <https://github.com/saehajoo/MonglePet/releases/tag/windows-v1.10.0-preview.1>
- [릴리스 노트](releases/1.10.0-preview.1.md)
- [빌드·설치·원격 자산 검증 결과](../../../AGENTS/work_plans/tasks/2026-12-04-windows-1-10-0-preview-release.md)
- 설치기: `MonglePet-Windows-1.10.0.25-x64-Setup.exe`, 65,346,360 bytes, 미서명 x64
- 설치기 SHA-256: `D98B1A19153C6EF13338150C711A6C4F01D28C407C58B34E0FF10FE5FD5C4735`
- `SHA256SUMS.txt`: 108 bytes, SHA-256 `3DF4EBD2BAF86CD5434BB9DC8D607A4E7CB472076C7541180772EE260BDD77D6`
- 게시된 두 자산을 다시 내려받아 로컬과 크기·해시 일치를 확인했다. 이전 Preview는 보존했다.
- Windows·macOS 통합 다운로드 화면 전달 자료: [PREVIEW_DOWNLOAD_HANDOFF.md](../../../AGENTS/guides/PREVIEW_DOWNLOAD_HANDOFF.md)
- 자체 웹사이트 반영과 운영 서버 배포는 별도 웹 저장소·서버 담당 범위다.

## Windows Preview EXE 설치기

코드 서명 자격 증명이 없는 Preview는 자체 웹사이트의 `MonglePet-Windows-<version>-x64-Setup.exe`를 기본 다운로드로 제공하고, GitHub Releases에 같은 파일과 `SHA256SUMS.txt`를 보조 사본으로 올린다. 설치기는 x64 unpackaged WinUI 3 앱과 .NET·Windows App SDK 런타임을 포함하며 관리자 권한 없이 현재 사용자에게 설치된다.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass `
    -File '.\apps\windows\scripts\New-WindowsExeInstaller.ps1' `
    -AllowUnsigned
```

공개 전 다음 값을 확인한다.

```powershell
Get-AuthenticodeSignature '.\dist\windows-exe\<version>\MonglePet-Windows-<version>-x64-Setup.exe'
Get-FileHash '.\dist\windows-exe\<version>\MonglePet-Windows-<version>-x64-Setup.exe' -Algorithm SHA256
```

미서명 Preview는 Windows SmartScreen 경고가 표시되거나 Smart App Control·조직 정책에서 차단될 수 있다. 다운로드 페이지에는 Windows 11 25H2 build 26200 이상·x64 요구사항, 미서명 Preview라는 사실, 정확한 파일명·크기·SHA-256과 수동 업데이트 방식을 함께 안내한다. 경고 우회 안내는 공식 웹 또는 GitHub Release에서 받은 파일의 SHA-256이 일치할 때만 제공한다.

업로드 순서는 버전별 Setup EXE와 SHA256SUMS를 먼저 올리고 다운로드 페이지 링크를 마지막에 교체한다. 새 버전은 기존 AppId를 유지한 설치기로 덮어 설치하며 제거는 앱 파일·바로가기·자동 실행만 정리하고 `%LOCALAPPDATA%\MonglePet` 데이터는 보존한다.

## Windows Preview 업데이트 배포 절차

공개된 1.10.0.25의 사용자는 업데이터 포함 버전을 직접 설치해야 한다. 이후 unpackaged x64 앱은 [Windows 전용 목록](https://raw.githubusercontent.com/saehajoo/MonglePet/main/updates/windows/latest.json)을 읽는다. 기존 QA 모드와 MSIX는 조회하지 않는다. 마지막 조회와 건너뛴 빌드는 `%LOCALAPPDATA%\MonglePet.Updates\preview.json`에만 저장한다.

1. 최신 main에서 앱 버전 네 번째 숫자를 이전 빌드보다 높인다. 설치기와 체크섬을 준비하고 저장소 루트에서 아래 명령을 실행한다. `$assets`는 새 설치기 디렉터리, `$notes`는 일반 텍스트 변경사항 파일이다. 이전 게시본이 있으면 반드시 그 서명 목록을 유지한 상태에서 실행한다.
2. 기본 `recommended`는 이전 필수 하한을 상속한다. 승인된 필수 배포만 `required`를 사용하고 변경사항에 이유를 명시한다. 서명 도구는 현재 사용자의 내보내기 금지 CNG 키 `MonglePet.Windows.Preview.Feed.v1`과 앱에 고정한 공개 키를 대조한다. 키를 잃으면 기존 설치본이 새 키를 신뢰하지 못하므로 수동 재설치 경로가 필요하다. 키를 덮어쓰거나 CI에 올리지 않는다.

```powershell
dotnet run --project apps/windows/tools/PreviewFeed -- sign $tag $assets $version $notes recommended
dotnet run --project apps/windows/tools/PreviewFeed -- verify $tag $assets
```

3. 확인과 게시 승인 후 `windows-vX.Y.Z-preview.N` GitHub Pre-release 초안에 EXE, SHA256SUMS.txt, 생성된 latest.json을 모두 올린 뒤 게시한다. 게시 이벤트에서 `windows-preview-feed.yml`이 원격 자산을 다시 받아 서명, 태그, 버전 증가, 필수 하한, 크기와 SHA-256을 검증한 뒤 main의 목록만 교체한다. 실패 시 이전 목록을 유지하고 원인 해소 후 재실행한다. raw 캐시 갱신 후 실제 앱 조회와 원격 파일 해시도 확인한다.
4. 이 서명은 버전 정보와 EXE의 해시를 보호한다. EXE 자체의 Authenticode는 미적용이다. Windows 보안 경고를 유지하며 향후 코드 서명으로 전환할 때 예상 게시자와 인증서 검증을 함께 추가한다. 설치 마법사가 종료 요청을 보내면 편집·가져오기·내보내기·저장 문제를 먼저 해소한다. 마지막 페이지에서 실행 선택을 유지하면 새 프로세스가 시작된다.

### 서명 키 점검과 분실 대응

- 게시 준비 전 배포용 Windows 계정에서 `dotnet run --project apps/windows/tools/PreviewFeed -- check-key`를 실행한다. 현재 사용자 전용, 내보내기 금지, 서명 전용 P-256 및 앱 공개 키 일치를 검사하고 임의 바이트 서명을 검증한다. 공개 키의 SPKI SHA-256은 `975640A1C93E293966F8851A58246EA06402A3D397751D1583115D8170CB3258`이다.
- 개인 키 파일을 복사하거나 로그에 기록하지 않는다. PC 교체나 계정 초기화 전에 키 접근을 다시 검사하고, 기존 키를 사용할 수 있을 때 새 공개 키를 신뢰하는 전환 버전과 이전 목록 검증 절차를 먼저 준비한다. 설치본·사용자 데이터 백업에는 서명 키가 포함되지 않는다.
- 키를 찾지 못하면 게시를 멈추고 기존 PC와 사용자 계정을 확인한다. 자동으로 새 키를 생성하거나 서명 검사를 해제하지 않는다. 복구할 수 없으면 새 키와 공개 키 지문을 별도 검토하고 이전 키를 신뢰하는 사용자에게 공식 수동 설치 경로를 안내한다. 새 신뢰 기준과 이전 필수 하한을 검증하는 배포 도구 변경을 승인한 후에만 새 목록을 게시한다.

## 향후 서명된 MSIX·App Installer 채널

코드 서명 자격 증명이 준비되면 신뢰 가능한 코드 서명이 적용된 버전별 MSIX, 고정 URL의 App Installer 파일과 SHA-256 체크섬을 자동 업데이트 채널로 추가할 수 있다. 사용자 웹사이트가 기본 다운로드 화면을 제공하고 GitHub Releases는 같은 산출물의 버전 기록과 보조 다운로드 경로로 사용한다.

현재 `Package.appxmanifest`의 `Publisher="CN=AppPublisher"`는 개발용 자리표시자다. 이 Publisher로 만든 미서명 MSIX는 공개하지 않는다.

## 첫 공개 버전 전에 고정할 값

1. 공개 코드 서명 인증서 또는 신뢰 가능한 원격 서명 서비스를 준비한다.
2. `Package.appxmanifest`의 `Identity Publisher`를 서명 인증서의 전체 subject와 정확히 같게 바꾼다.
3. `PublisherDisplayName`을 웹사이트에 표시할 배포자 이름으로 바꾼다.
4. 현재 `Identity Name`을 유지할지 최종 확인한다.
5. 첫 공개 설치 이후에는 `Identity Name`과 `Publisher`를 바꾸지 않는다. 바꾸면 Windows가 다른 앱으로 인식하고 기존 설치의 자동 업데이트가 끊긴다.

PFX 파일, 비밀번호, 인증서 저장소 내보내기와 서명 서비스 자격 증명은 저장소에 넣지 않는다.

## 서명된 MSIX 만들기

인증서를 `Cert:\CurrentUser\My`에 설치했다면 다음 명령으로 코드 서명 인증서와 subject를 확인할 수 있다.

```powershell
Get-ChildItem Cert:\CurrentUser\My -CodeSigningCert |
    Select-Object Subject, Thumbprint, NotAfter
```

manifest의 Publisher를 인증서 subject로 갱신한 뒤 저장소 루트에서 Release MSIX를 만든다. 아래의 thumbprint는 실제 인증서 값으로 교체한다.

```powershell
$certificateThumbprint = '<CODE-SIGNING-CERTIFICATE-THUMBPRINT>'

dotnet msbuild apps/windows/src/MonglePet.Windows/MonglePet.Windows.csproj `
    /restore `
    /p:Configuration=Release `
    /p:Platform=x64 `
    /p:RuntimeIdentifier=win-x64 `
    /p:GenerateAppxPackageOnBuild=true `
    /p:UapAppxPackageBuildMode=SideloadOnly `
    /p:AppxBundle=Never `
    /p:AppxPackageSigningEnabled=true `
    /p:PackageCertificateThumbprint=$certificateThumbprint
```

사용하는 서명 방식이 MSBuild 단계에서 RFC 3161 타임스탬프를 넣지 않는다면, 서명 서비스나 `SignTool` 단계에서 타임스탬프를 추가해야 한다. 인증서 만료 뒤에도 기존 배포 파일의 서명을 검증하기 위해 필요하다.

## App Installer와 체크섬 만들기

서명된 MSIX 경로를 지정하면 스크립트가 패키지 내부 manifest를 직접 읽고 서명 상태, Publisher, 인증서 subject와 타임스탬프를 검증한다.

```powershell
.\apps\windows\scripts\New-WindowsReleaseArtifacts.ps1 `
    -MsixPath '.\apps\windows\src\MonglePet.Windows\AppPackages\<SIGNED-PACKAGE>\MonglePet.Windows_<VERSION>_x64.msix' `
    -BaseUri 'https://dev.mapleroom.kr/monglepet/downloads/windows'
```

현재 PC처럼 PowerShell 스크립트 실행 정책이 차단된 환경에서는 시스템 정책을 변경하지 않고 이번 프로세스에만 우회 옵션을 준다.

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass `
    -File '.\apps\windows\scripts\New-WindowsReleaseArtifacts.ps1' `
    -MsixPath '.\apps\windows\src\MonglePet.Windows\AppPackages\<SIGNED-PACKAGE>\MonglePet.Windows_<VERSION>_x64.msix' `
    -BaseUri 'https://dev.mapleroom.kr/monglepet/downloads/windows'
```

기본 출력은 다음과 같다.

```text
dist/windows/
├─ MonglePet.appinstaller
└─ 1.0.0.13/
   ├─ MonglePet-Windows-1.0.0.13-x64.msix
   ├─ MonglePet.appinstaller
   └─ SHA256SUMS.txt
```

같은 버전 폴더를 의도적으로 다시 만들 때만 `-OverwriteVersion`을 사용한다. `-AllowUnsigned`, `-AllowDevelopmentPublisher`, `-AllowMissingTimestamp`는 내부 구조 검증을 위한 옵션이며 그 결과물을 공개하면 안 된다.

생성되는 App Installer는 앱 실행 시 업데이트를 확인하고 Windows의 백그라운드 확인도 허용한다. 새 릴리스에서는 MSIX `Identity Version`을 반드시 이전 공개 버전보다 높인다.

## 웹 업로드 순서

다음 순서로 올려야 기존 사용자가 아직 업로드되지 않은 MSIX를 참조하지 않는다.

1. `/<version>/MonglePet-Windows-<version>-x64.msix`
2. `/<version>/MonglePet.appinstaller`
3. `/<version>/SHA256SUMS.txt`
4. 마지막에 고정 URL `/MonglePet.appinstaller`

웹 서버는 HTTPS를 사용하고 다음 MIME type을 제공한다.

```text
.msix          application/msix
.msixbundle    application/msixbundle
.appinstaller  application/appinstaller
```

다운로드 페이지의 기본 버튼은 고정된 `MonglePet.appinstaller`를 가리킨다. 직접 설치가 필요한 사용자를 위해 같은 버전의 MSIX와 SHA256SUMS 링크도 함께 제공한다. GitHub Release에는 버전별 MSIX, App Installer 사본과 SHA256SUMS를 동일한 이름으로 올린다.

## 공개 전 확인

```powershell
Get-AuthenticodeSignature '.\dist\windows\<version>\MonglePet-Windows-<version>-x64.msix' |
    Format-List Status, StatusMessage, SignerCertificate, TimeStamperCertificate

Get-FileHash '.\dist\windows\<version>\MonglePet-Windows-<version>-x64.msix' -Algorithm SHA256
```

깨끗한 Windows 사용자 계정 또는 별도 PC에서 최초 설치, 시작 메뉴 실행, 로그인 자동 실행, 업데이트, 제거와 재설치를 확인한다. 업데이트 시험은 낮은 버전을 설치한 뒤 높은 버전의 MSIX와 App Installer를 시험 HTTPS 위치에 올려 수행한다.
