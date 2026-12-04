# MonglePet 아키텍처

## 목표

MonglePet은 플랫폼별로 상시 실행되는 네이티브 앱이므로 제품 규칙, 시스템 감지, 애니메이션 재생, 창 표시와 저장을 분리한다. 핵심 도메인 규칙은 운영체제 API 없이 테스트할 수 있어야 하며 플랫폼 사이에는 소스 코드 대신 데이터 규격과 검증 시나리오를 공유한다.

## 멀티펫 실행 경계

멀티펫에서는 펫 패키지의 `packageID`, 로컬 라이브러리의 `installationID`와 화면 실행 단위의 `instanceID`를 분리한다. 앱 Coordinator는 하나의 현재 펫을 직접 소유하지 않고 인스턴스 ID별 runtime context를 관리하는 `PetInstanceManager` 역할로 전환한다.

각 runtime context는 오버레이 창, 프레임·행동 playback, 이동, 쓰다듬기와 말풍선 상태를 소유한다. 전면 앱·입력 없음·잠금·절전, 포인터·모니터 snapshot과 디코딩 이미지·알파 마스크 캐시는 프로세스 전체 서비스가 한 번만 만들고 활성 context에 배포한다. 같은 설치 펫의 여러 인스턴스는 불변 펫 정의와 자산을 공유하지만 사용자 구분 이름, 위치, 표시 상태, 스케줄러와 설정 프로필은 독립적으로 유지한다. 단독으로 사용하는 가져온 installation은 첫 편집 저장 때 같은 UUID로 편집 가능 상태를 전환하고, 내장 또는 공유 원본 정의를 편집할 때는 새 editable installation을 만든 뒤 선택한 인스턴스만 재연결해 변경이 다른 인스턴스로 전파되지 않게 한다.

macOS에서 `PetRuntimeContext`가 `PetWindowController`, playback·behavior·speech runtime과 movement controller·lifecycle을 묶어 소유하고, `PetInstanceManager`가 `instanceID`별 context와 공통 activity·reduce motion 전달을 관리한다. 저장된 모든 활성 인스턴스는 `displayOrder` 순서대로 각자의 context와 `NSPanel`을 만들고, 선택 ID는 설정 편집과 상태 메뉴 대상을 가리킬 뿐 다른 context를 종료하지 않는다. 한 인스턴스의 표시 상태·overlay·프로필 변경은 런타임에 필요한 선택 view만 비교해 해당 context에만 적용한다. 찾을 수 없거나 로드하지 못한 설치 펫은 그 인스턴스만 복원에서 제외하고 정상 인스턴스의 시작을 계속하며, 사용자 복구 UI와 단계적 시작 journal은 후속 안전 시작 단계에서 연결한다.

설정 복원은 모든 창을 동시에 만들지 않고 저장된 활성 순서로 단계적으로 수행한다. 각 인스턴스 활성화 전후의 복구 marker를 기록해 비정상 종료 뒤 문제 후보를 자동 재시도하지 않고 안전 시작 화면에서 개별 복원한다. 고정된 사용자 마릿수 제한은 두지 않되 설정 파일 크기·구조 검증과 성능 경고를 유지한다. CPU·메모리 기준 초과 시 runtime manager가 인스턴스를 임의로 중지하지 않으며 사용자가 개별 또는 전체 일시정지를 선택한다.

각 인스턴스는 영속적인 `displayOrder`를 가지며 마지막 클릭이나 드래그와 무관하게 사용자가 정한 앞뒤 순서를 유지한다. macOS는 여러 `NSPanel`의 window ordering을, Windows는 여러 topmost `HWND`의 `SetWindowPos` 순서를 이 값으로 다시 적용한다. 펫끼리의 충돌과 말풍선끼리의 충돌 회피는 이 단계의 실행 계층에 포함하지 않는다.

macOS는 여러 `NSPanel` context, Windows는 여러 최상위 Win32 `HWND`·Composition context를 사용한다. 플랫폼 UI 코드는 공유하지 않으며 schema-v11 DTO, 마이그레이션 fixture, 자원 상태와 복구 시나리오만 공통 계약으로 유지한다.

## 저장소 구조

### 공통 이동 범위 실행 경계

schema-v17의 `globalMovementBoundary`는 최상위 앱 설정이다. `PetInstanceManager`의 런타임 변경 비교에 포함하며, 각 context는 저장 overlay를 바꾸지 않고 유효 범위만 movement controller에 제공한다. 위치 저장 callback에 공통 범위가 개별 범위로 섞여 들어가지 않게 한다. 화면 범위 미리보기는 이동 엔진과 같은 geometry resolver를 쓰는 일시적 클릭 통과 `NSPanel`이며 화면 캡처나 새 권한을 요구하지 않는다.

`MovementBoundaryDraft`는 여백 UI와 저장 사각형의 변환만 담당한다. `MovementBoundaryEditor`에서 초안을 편집하고 적용할 때 한 번 세션에 전달한다. 드래그 중 디스크 저장·모든 runtime 갱신을 하지 않는다. 공통 ON/OFF는 별도 즉시 적용 옵션이다.

설정창의 `PetAnimationPreviewView`는 SwiftUI environment로 전달받은 런타임 `PetPresentationResourceCache`를 재사용한다. 캐시가 없는 설치 이미지는 전용 actor에서 읽으며 동일 설치의 동시 로드를 합친다. 무효화 세대와 coordinator 작업 취소로 오래된 결과를 버린다. 미리보기 shell은 내장 이미지를 선행 로드하지 않는다. 선택한 목록 카드만 재생하고 창 가시성·스크롤 영역에 따라 timer를 멈춘다. 프레임 tick은 SwiftUI 설정 전체에 발행하지 않는다.

```text
MonglePet/
├── apps/
│   ├── macos/
│   │   ├── MonglePet.xcodeproj
│   │   ├── MonglePet/
│   │   ├── MonglePetTests/
│   │   ├── MonglePetUITests/
│   │   └── Scripts/
│   └── windows/
├── shared/
│   └── Samples/
├── AGENTS/
└── AGENTS.md
```

- macOS와 Windows는 독립적인 네이티브 프로젝트, UI, 시스템 adapter와 배포 체계를 사용한다.
- 루트 `AGENTS/`는 제품 정의, 공통 데이터 명세와 장기 작업 계획을 관리한다.
- `shared/`에는 `.monglepet` 샘플과 후속 스키마 fixture·공통 시나리오만 둔다.
- 화면 좌표, 모니터 식별자와 운영체제별 앱 식별자는 공유 데이터로 취급하지 않는다.
- 아래 기본 구조와 계층 책임은 현재 구현된 `apps/macos/` 앱을 기준으로 한다.

### Windows 후속 구조

- Windows 앱은 C#·.NET과 Windows App SDK를 기반으로 구현하고 설정 및 일반 앱 UI에는 WinUI 3를 사용한다.
- Windows `MonglePet.Activity` 계층은 WinUI와 설정 저장에서 분리해 전면 앱 식별자, 입력 없음 시간과 세션·전원 상태를 `ActivitySnapshot`으로 변환한다. 같은 계층의 application catalog는 창 제목을 읽지 않고 보이는 소유자 없는 일반 최상위 창의 프로세스만 후보화하며, 선택용 이름·아이콘·실행 파일 경로는 메모리에만 두고 `pfn:` 또는 `exe:` 식별자만 설정 경계로 전달한다. `MonglePet.Windows`의 1초 monitor가 activity source와 오버레이 HWND 메시지의 생명주기만 연결한다.
- Windows `WindowsFrontmostWindowProvider`는 창 제목을 읽지 않고 `GetForegroundWindow`의 PID와 `EnumWindows`·DWM의 표시 여부, owner·tool·cloaked 속성 및 frame bounds만 사용한다. 같은 foreground HWND·PID의 대표 창은 최대 1초 캐시하며 화면 환경이나 이동 범위 변경에서 무효화한다. 순수 resolver가 알려진 작업 영역과 겹치는 일반 창 중 가시 면적이 가장 큰 창을 고르고, 전체 화면·작은 창·조회 실패는 작업 영역 자유 이동으로 복구한다.
- 펫 오버레이는 WinUI 창이나 WPF 투명 창에 종속시키지 않고 별도 Win32 `HWND`로 구성한다. 투명·비활성·항상 위·클릭 통과와 다중 모니터 창 정책은 명시적인 Win32 adapter가 담당한다.
- 펫 프레임, 이동과 말풍선은 `Microsoft.UI.Composition` Visual layer로 합성해 하드웨어 가속과 UI 스레드 독립 애니메이션을 우선한다.
- Windows 말풍선은 펫 HWND가 소유하는 별도 non-activating·click-through Win32 `WS_POPUP`이며 WinUI 3 `DesktopWindowXamlSource`의 투명 XAML Island로 동적 텍스트·테마·꼬리를 합성한다. 순수 `PetSpeechRuntime`과 좌상단 좌표 `PetSpeechBubblePlacement`가 행동 우선·일회성 timer와 모니터 작업 영역 경계 보정을 담당하고, 표시 창은 현재 presentation을 렌더링하고 부모 이동을 추적하는 역할만 맡는다.
- notification area, 전면 앱, 입력 없음과 모니터 감지는 Win32 경계로 분리하고 C#에서는 CsWin32 기반의 타입 안전한 interop을 우선한다.
- Windows `MonglePet.Shell` 계층은 `Shell_NotifyIcon` 아이콘, 네이티브 popup menu와 모니터 작업 영역 배치를 WinUI 화면에서 분리한다. 숨은 callback `HWND`가 Explorer의 `TaskbarCreated` 메시지에서 아이콘을 다시 등록하고, 메뉴를 열 때마다 앱이 제공한 현재 상태 snapshot으로 항목을 구성한다.
- 설정 WinUI 창의 X 닫기는 `AppWindow.Hide`로 창만 숨기고 overlay·행동 runtime·notification area는 유지한다. notification area의 명시적 종료는 native callback이 반환된 다음 UI queue에서 실행한다. 설정 Page의 timer·event 구독을 먼저 끊고 장기 실행 자원을 정리한 뒤 마지막 WinUI 창을 닫아 앱 생명주기가 프로세스를 끝내게 하며, 창이 없는 예외 경로에서만 `Application.Exit`을 사용한다.
- Windows 순수 이동 Geometry는 WinUI·Win32와 분리해 작업 영역 safe bounds, 마우스 따라가기·자유 이동·도망 목표, 속도 advance와 좌상단 원점 방향을 계산한다. `PetMovementRuntime`만 현재 포인터·모니터 adapter와 33ms 이동 tick을 연결하며 위치 고정 또는 비활성 상태에는 지속 이동 timer를 두지 않는다.
- 자유 이동의 전면 창 선호 목표는 대표 창 bounds와 현재 이동 범위 작업 영역의 교집합 안에서 펫 전체가 들어가는 원점만 사용한다. 설정이 꺼졌거나 창이 펫보다 작고 교집합이 없으면 native 창 열거 없이 기존 화면 무작위 목표를 사용한다.
- Windows `PetFrameAlphaMask`는 현재 frame을 최대 64px RGBA 마스크로 축소해 aspect-fit 여백을 제외한 실제 표시 픽셀을 판정한다. `PetFrameAlphaMaskLoader`는 Windows Imaging decoder로 atlas의 frame 영역을 비동기·순차 preload하고 캐시하며 실패 시 상호작용만 비활성화해 Composition 재생을 유지한다. 쓰다듬기와 클릭 통과 겹침 투명화는 `PetMovementRuntime`의 단일 100ms 포인터 관찰을 공유하고, 두 기능이 모두 꺼지면 timer와 알파 디코딩을 시작하지 않는다.
- 자동 이동 원점은 설정에 저장하지 않는다. overlay의 비활성 `HTCAPTION` 드래그 완료와 notification area의 명시적 현재 화면 이동만 화면 식별자·원점을 저장하며 화면 구성 변경에서 위치 고정 원점만 작업 영역 안으로 보정한다.
- 쓰다듬기는 항상 최상위다. 자동 모드의 좌표 이동과 행동 표시는 `표시 및 이동`, `입력 없음 규칙`, `앱 사용 규칙`의 사용자 목록 순서를 따른다. 일치 규칙이 이동보다 앞이면 이동 runtime을 비활성화하고 현재 위치에서 규칙 행동을 표시하며, 규칙 해제 후 현재 위치에서 이동을 다시 시작한다. 이동이 앞이면 이동 좌표와 이동 행동을 유지한다. 기본 행동 scheduler의 시간축은 우선 표시 중에도 보존하고, 쓰다듬기는 한 모션 사이클 동안 행동 시간축을 멈춘 뒤 최신 이동 또는 중단한 행동으로 복귀한다.
- 행동 규칙, 패키지, 설정과 마이그레이션은 관리형 C# 계층에 유지한다.
- 실행 시 package identity를 먼저 감지한다. packaged 앱은 `ApplicationData.Current.LocalFolder\MonglePet`, unpackaged EXE는 `%LOCALAPPDATA%\MonglePet`을 설정과 펫 라이브러리 루트로 사용한다. unpackaged 대상이 비어 있을 때만 알려진 기존 MSIX `LocalState\MonglePet`을 임시 staging으로 복사한 뒤 원자적으로 이동하며 원본은 삭제하지 않는다.
- Windows `PetLibraryStore`는 선택한 데이터 루트와 같은 볼륨의 staging 사본을 전체 재검증한 뒤 UUID 최종 경로로 rename하고, 교체 시 backup rename과 rollback을 사용한다.
- 자동 실행은 packaged 앱에서 MSIX `StartupTask`, unpackaged 앱에서 현재 사용자 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`을 사용한다. unpackaged 값은 인용된 현재 실행 파일 경로와 `--startup` 인수가 정확히 일치할 때만 활성 상태로 취급하고 제거한다.
- unpackaged 배포는 .NET과 Windows App SDK를 포함한 x64 self-contained 다중 파일 publish를 `%LOCALAPPDATA%\Programs\MonglePet`에 설치한다. Inno Setup AppId와 데이터 경로는 버전 사이에 고정하며 제거는 설치 파일·바로가기·일치하는 자동 실행 값만 지우고 사용자 데이터를 보존한다.
- Windows `PetPackageImporter`는 설치 전 원본 전체 SHA-256과 패키지·권장 프로필 검토 결과를 만들고 설치 직전에 다시 검토해 변경된 원본을 거부한다. 일반 가져오기 staging에서는 `monglepet-editor.json`을 제거한다.
- Windows `PetPackageExporter`는 설치 폴더를 직접 압축하지 않고 현재 manifest와 참조 미리보기·atlas, 선택한 schema-v7 권장 프로필만 임시 payload에 구성한다. loader 재검증과 안전한 archive extractor 왕복 뒤 목적지와 같은 디렉터리의 임시 파일을 원자적으로 교체한다.
- Windows `AppSettingsStore`는 schema-v1부터 v10까지 순차 구조 변환한 schema-v11 전체 Domain 설정을 같은 볼륨 임시 파일의 flush 뒤 overwrite rename으로 교체한다. 구조 보존 JSON mapper는 활성 인스턴스·독립 프로필·선택 참조와 overlay, 행동 프로필·루틴·규칙, 이동·방향 모션, 쓰다듬기와 말풍선 정책·대사·테마·배치를 항목 단위로 복구하고 살아남은 항목의 알 수 없는 확장 필드를 유지한다. Domain 전체 저장은 자동 복구하지 않고 UUID·프로필 소유권·표시 순서·범위·컬렉션·참조·대비를 검증해 잘못된 상태를 거부한다. v1은 선택 펫 manifest에서 모션 주기를 해석하며 필요한 펫 정의를 얻지 못하면 원본과 쓰기 차단 상태를 유지한다. 손상·초과 크기 파일은 격리하고 미래 schema는 원본 보호를 위해 쓰기를 차단한다.
- WPF layered window는 구현 기준이 아니라 초기 성능 비교 또는 Composition 방식의 치명적인 호환성 문제가 확인된 경우의 대안으로만 검토한다.
- C++/WinRT는 프로파일링으로 확인한 렌더링·디코딩·메모리 복사 병목이 C#과 Composition 최적화 후에도 성능 기준을 넘는 경우에만 독립 네이티브 모듈로 검토한다.

### 웹 커뮤니티 경계

- 웹 커뮤니티는 MonglePet 저장소의 `apps/` 아래에 추가하지 않고 별도 Git 저장소, 데이터베이스와 배포 체계를 사용한다.
- MonglePet 저장소는 `.monglepet`, 권장 프로필, JSON Schema와 정상·오류·악성 fixture의 단일 원본이다.
- 웹 저장소에는 계약의 원본 Git commit과 schema 버전을 명시한 사본만 전달하고 서버에서 규격을 독자적으로 확장하지 않는다.
- 업로드된 패키지는 비공개 quarantine에서 서버가 다시 검사하고 검증된 immutable 원본과 웹용 파생 미리보기를 분리해 저장한다.
- 데스크톱 앱은 향후 catalog API를 사용하더라도 다운로드한 패키지의 기존 로컬 검증을 생략하지 않는다.
- 상세 서비스·보안·배포 경계는 `../guides/WEB_COMMUNITY_HANDOFF.md`를 따른다.

## 기본 구조

```text
MonglePetApp
├── AppCoordinator
├── Domain
│   ├── PetDefinition / Motion
│   ├── BehaviorMode / BehaviorSequence
│   ├── ActivitySnapshot
│   └── BehaviorResolver
├── Activity
│   ├── FrontmostApplicationMonitor
│   ├── IdleTimeMonitor
│   └── SystemSessionMonitor
├── PetLibrary
│   ├── PackageImporter
│   ├── PackageValidator
│   ├── PackageEditor / PackageExporter
│   └── PetLibraryStore
├── Runtime
│   ├── PetRuntime
│   ├── MotionScheduler
│   ├── PetSpeechRuntime
│   └── FramePlayer
├── Overlay
│   ├── PetWindowController
│   ├── PetMovementController
│   ├── PetMovementLifecycle
│   ├── PetSpeechBubbleWindowController
│   ├── PetWindow
│   └── PetView
├── Settings
│   ├── AppSettings / StoredAppSettings
│   ├── AppSettingsMapper
│   ├── AppSettingsStore
│   └── SwiftUI Views
└── MenuBar
    └── MenuBarController
```

실제 소스 디렉터리는 기능 구현이 시작될 때 이 책임 구분을 기준으로 만들며, 내용이 거의 없는 디렉터리를 미리 대량으로 생성하지 않는다.

## 계층 책임

### AppCoordinator

- 앱 시작과 종료 순서를 관리한다.
- 메뉴 막대, 설정 창, 펫 런타임과 시스템 감지기의 생명주기를 연결한다.
- 제품 규칙을 직접 구현하지 않는다.
- 기본 SwiftUI `WindowGroup`에 앱 생명주기를 의존하지 않는다.
- 앱 시작 시 `NSStatusItem`과 펫 오버레이를 구성하고 설정창은 사용자 요청이 있을 때만 연다.

### Domain

- AppKit, SwiftUI, 파일 시스템과 시스템 이벤트 API를 참조하지 않는 순수 Swift 코드다.
- 펫, 모션, 행동 목록, 자동 규칙과 활동 스냅샷을 정의한다.
- `BehaviorResolver`는 현재 모드, 설정과 `ActivitySnapshot`으로 실행할 행동 목록을 결정한다.
- 상세 규칙은 `../specifications/BEHAVIOR_MODEL.md`를 따른다.

### Activity

- 전면 앱, 유휴 시간, 화면 잠금과 절전 상태를 감지한다.
- 전면 앱은 `NSWorkspace` 활성화 알림에서 bundle identifier만 읽고, 유휴 시간은 `CGEventSource`의 모든 입력 이후 경과 시간만 1초 간격으로 확인한다.
- 사용자 세션 비활성화와 화면 수면을 화면 사용 불가 상태로 합쳐 `ActivitySnapshot.isScreenLocked`에 전달한다.
- 화면 사용 불가 또는 시스템 절전 중에는 유휴 polling을 중단하고 복귀 시 즉시 새 snapshot을 만든다.
- 시스템 정보를 `ActivitySnapshot`으로 변환할 뿐 행동을 직접 선택하지 않는다.
- 실제 키 입력이나 화면 내용을 수집하지 않는다.
- snapshot은 메모리에만 유지하고 활동 기록이나 통계를 저장하지 않는다.

### PetLibrary

- 외부 파일 가져오기, 검증, 설치와 제거를 담당한다.
- Codex, GIF/APNG와 PNG 시퀀스 adapter는 호환 입력을 스키마 버전 1 `.monglepet` 디렉터리로 변환하고 기존 로더로 다시 검증한다.
- 호환 adapter가 만든 PNG atlas와 manifest도 일반 패키지와 동일한 설치 경계를 사용하며 런타임에 별도 형식을 노출하지 않는다.
- 패키지는 임시 위치에서 전체 검증한 뒤 앱 라이브러리에 원자적으로 설치한다.
- 사용자 선택 파일의 security-scoped 접근은 검사와 추출 동안만 유지하고 bookmark를 저장하지 않는다.
- App Sandbox의 사용자 선택 파일 권한은 가져오기와 내보내기를 모두 지원하도록 read/write로 제한하며, 선택하지 않은 임의 파일이나 폴더 접근 권한은 추가하지 않는다.
- ZIP 엔트리를 사전 검증한 뒤 개별 추출하며 심볼릭 링크와 경로 충돌을 허용하지 않는다.
- 라이브러리와 같은 볼륨의 staging에서 다시 검증한 뒤 UUID 최종 경로로 rename 또는 replace한다.
- 사용자 펫 편집은 설치 디렉터리에 직접 쓰지 않고 임시 사본을 수정·재검증한 뒤 같은 설치 UUID로 원자적 교체한다.
- 사용자 UI는 모든 펫에 동일한 편집 기능을 제공한다. 단독으로 사용 중인 가져온 installation은 최초 저장 때 같은 UUID로 편집 가능 상태를 원자적으로 전환하고, 내장 또는 공유 installation은 선택 instance만 새 editable installation에 연결하는 copy-on-write를 사용한다.
- 공유 내보내기는 편집 marker와 설치 식별자를 제외한 표준 `.monglepet` 아카이브를 생성하고 펫 데이터와 분리된 버전 지정 `recommended-profile.json`에 공유 가능한 행동·이동·말풍선 제작자 설정을 포함한다. 가져오기는 유효한 제작자 설정을 새 instance/profile에 자동 적용하며 기존 instance나 전역 설정을 변경하지 않는다.
- `pet.json`의 선택적 호환 정보는 펫 자체 버전과 분리해 제작에 사용한 앱 버전과 필수 최소 앱 버전을 기록한다. 필드가 없는 기존 패키지는 허용하고 최소 버전 미충족만 설치를 차단한다.
- 상세 형식과 보안 제한은 `../specifications/PET_PACKAGE.md`를 따른다.

### Runtime

- `PetBehaviorRuntime`은 `BehaviorResolver`의 결정과 `MotionScheduler` 상태를 실제 `FramePlayer` 재생으로 연결한다.
- `MotionScheduler`는 선택된 행동 목록을 시간에 따라 진행한다.
- 행동 단계는 선택 애니메이션의 전체 사이클을 `repeatCount`회 재생한다. 일반 행동은 모든 단계를 한 번 통과한 뒤 마지막 프레임을 유지하고, 완전히 같은 완료 행동의 반복 요청도 재시작하지 않는다. 다른 일반 행동 또는 같은 ID의 편집된 행동은 즉시 첫 단계·첫 프레임으로 교체한다. 이동 행동만 실제 이동 중 별도 scheduler에서 반복한다.
- 상호작용은 즉시 시작해 기존 행동 단계의 남은 시간을 보존하고, 완료 후 같은 위치로 복귀한다.
- 자동 이동 컨트롤러가 `moving`을 보고하면 실제 적용된 패널 좌표 변화량을 4방향 또는 8방향으로 분류하고 모드별 설정에서 해석한 이동 행동을 별도 재생 계층에 올린다. 일치한 자동 규칙이 목록에서 이동보다 앞이면 이동 lifecycle을 비활성화해 timer·목표·이동 행동을 정리하고 현재 위치에서 규칙 행동을 표시하며, 규칙 해제 후 현재 위치에서 이동을 재개한다. 이동이 규칙보다 앞이면 이동 좌표와 이동 행동을 유지한다. 일회성 상호작용은 이 둘보다 우선하고, 종료 후 당시 우선순위에 맞는 행동으로 복귀한다.
- 스케줄러는 wall clock을 직접 읽지 않고 monotonic clock에서 계산된 경과 `Duration`만 입력받는다.
- `FramePlayer`는 모션 프레임만 렌더링하며 자동·수동 모드 같은 제품 규칙을 알지 못한다.
- 행동 단계 진행은 지속 polling하지 않고 현재 사이클의 남은 시간에 맞춘 일회성 main run loop timer를 사용한다.
- 프레임별 `duration`이 재생 속도의 단일 원본이며 행동 단계에는 별도 배속을 저장하지 않는다.
- 같은 행동이 유지될 때 불필요하게 재시작하지 않는다.
- 입력 없음 규칙은 설정한 시간 임계값으로 진입하고, 1초 활동 polling에서 입력 재개가 확인되면 별도 이탈 지연 없이 최신 일반 행동으로 즉시 교체한다.
- `PetSpeechRuntime`은 표시 종료와 주기 대기 timer를 각각 소유한다. Windows adapter는 설정창 가시성에 영향받지 않는 one-shot thread timer로 기다린 뒤 generation을 확인하고 DispatcherQueue에서 presentation을 적용한다. 실제 행동 루틴 ID가 바뀌면 연결된 행동 대사를 주기 대사보다 우선해 한 번 표시하고, 연결된 대사가 없을 때는 펫별 닫기·유지 정책을 적용한다. 이동 애니메이션과 쓰다듬기 덮어쓰기는 새 행동 진입으로 취급하지 않는다.
- Windows `PetFrameCompositionPlayer`는 서로 다른 atlas의 행동으로 전환할 때 새 `LoadedImageSurface`가 디코딩될 때까지 현재 surface와 마지막 프레임을 유지한다. 새 surface의 로드가 성공한 뒤 brush를 한 번에 교체하고 이전 surface를 해제해 행동 경계의 투명 프레임을 만들지 않는다.
- 주기 대사는 독립 사용 여부와 순차·무작위 순서를 가진다. 시간 지정 대사는 숨은 뒤 전체 주기를 다시 기다리고, 다음 대사까지 유지하는 대사는 행동·주기 출처와 관계없이 표시 시점부터 주기를 계산해 교체한다. 설정에서 주기를 변경하면 이전 예약을 취소하고 새 간격으로 다시 예약한다.
- 말풍선은 재우기·잠금·절전에서 두 timer와 현재 표시를 즉시 중지하고 활성 상태로 돌아왔을 때 필요한 주기 timer만 다시 예약한다.

### Overlay

- 투명하고 테두리가 없는 non-activating `NSPanel`을 사용한다.
- 창 활성화 없이 펫을 표시하고 다른 앱의 키 윈도우 상태를 빼앗지 않는다.
- 일반 앱 위에 표시하되 화면 보호기와 화면 잠금보다 높은 창 레벨은 사용하지 않는다.
- `.canJoinAllSpaces`와 `.fullScreenAuxiliary`에 해당하는 동작을 지원한다.
- 위치, 크기, 창 레벨, Space 동작과 클릭 통과를 관리한다.
- SwiftUI 설정 화면과 펫 렌더링 창의 책임을 분리한다.
- 화면 구성 변경 시 패널 전체가 모든 디스플레이 밖으로 벗어나지 않도록 위치를 보정한다.
- `PetMovementController`는 위치 고정, 마우스 따라가기, 자유 이동과 마우스 도망가기 상태를 관리한다. 행동 결정은 소유하지 않지만 실제 적용 좌표로 방향을 분류하고 펫별 이동 설정의 모션 참조를 해석해 재생 조정기에 전달한다.
- `PetMovementController`는 비고정 모드이면서 이동 허용 상태일 때만 일회성 main run loop timer를 예약한다. 이동 중에는 약 33ms, 정지한 커서 감시는 100ms, 입력 환경을 얻지 못한 재시도는 1초 간격을 사용하고 자유 이동 도착 후에는 고빈도 tick 대신 설정된 대기 timer 하나만 유지한다.
- 좌표가 실제 변한 tick만 `PetMovementActivity.isMoving`을 보고하고 150ms 정지 히스테리시스 뒤 정지로 전환한다. 방향 분류는 목표 벡터가 아닌 적용 후 패널 원점의 변화량을 사용하고 8도 각도 히스테리시스로 경계 떨림을 막는다. 정확한 방향이 미지정이면 실제 이동과 같은 쪽을 향하는 사용 가능 방향 가운데 각도가 가장 가까운 애니메이션을 자동 선택하고, 이후 모드 공통 fallback으로 내려간다. 모두 미지정이면 `nil`로 보고해 기존 행동 표시를 유지한다.
- `PetMovementGeometry`는 AppKit과 화면 API를 참조하지 않는 `Double` 기반 좌표·크기·화면·창 모델로 안전한 원점 범위, 커서 목표, 자유 이동 목표, 도망 목표와 속도 보간을 계산한다. 내부 좌표는 좌하단 원점을 사용하며 Core Graphics 창 좌표 변환은 시스템 provider 경계에서 한 번만 수행한다.
- 마우스 따라가기와 도망가기는 현재 포인터 위치를 메모리에서만 읽는다. 도망가기는 포인터와 펫 사각형 사이 최단 거리가 감지 거리 안이면 반대 방향을 우선하고, 현재 화면 경계에 막히면 이동 범위가 허용하는 인접 화면 후보 중 실제로 포인터와 멀어지는 원점을 선택한다. 선택 화면이나 사용자 지정 영역은 화면 전환보다 우선한다. 해제 거리는 감지 거리보다 크게 계산해 경계 진동을 막는다. 자유 이동은 안전한 화면 영역 안에서 목표를 만들며 선택적으로 전면 앱의 대표 창 주변을 선호한다.
- 전면 앱 창 탐색은 `NSWorkspace`의 PID와 `CGWindowListCopyWindowInfo`의 소유 PID·layer·alpha·bounds만 사용한다. 창 제목과 내용은 읽지 않으며 같은 PID 조회는 기본 1초 동안 캐시한다.
- 대표 창은 화면에 보이는 일반 layer 창 중 가시 면적이 가장 큰 창으로 고르고, 전체 화면에 가까운 창·유효한 창 없음·조회 실패는 현재 화면의 `visibleFrame` 목표로 복구한다. 정확한 접근성 창 추적은 초기 범위에 포함하지 않는다.
- `PetWindowController`는 현재 패널 원점·크기와 자동 이동 원점 적용 adapter만 제공한다. 자동 이동으로 바뀐 원점은 사용자 드래그 완료 callback을 발생시키지 않는다.
- `PetMovementLifecycle`은 깨움, 잠금·절전, 사용자 드래그와 macOS 동작 줄이기 상태를 하나의 이동 허용 값으로 합친다. 이 조건이 꺼지면 예약 timer와 이동 상태를 즉시 중지한다.
- 디스플레이 구성이나 펫 크기가 바뀌면 대표 창 캐시와 자유 이동 목표를 무효화하고 현재 화면 환경에서 다시 계산한다.
- 다중 모니터 경로는 목적지만 대상 화면으로 보정하지 않고 펫 전체가 통과할 수 있는 화면 경계 지점을 경유한다. 화면 사이에 연속 영역이 없으면 기존 화면 경계에서 대상 화면 진입점으로 한 번만 전환하며, 요청한 진입점과 적용 후 실제 패널 원점이 일치하지 않으면 대상 화면의 안전한 최종 목표로 복구하고 다음 tick에서 경로를 다시 계산한다.
- 자동 이동 범위는 schema-v17의 공통 옵션이 켜졌으면 공통 값을, 꺼졌으면 개별 overlay 값을 사용한다. 마우스 따라가기와 도망가기 목표는 범위 경계로 제한하고 자유 이동 목표는 범위 안에서만 생성하며 위치 고정에는 적용하지 않는다.
- 기본 투명도는 `PetWindowController`가 적용한다. `PetPointerOverlapLifecycle`은 클릭 통과 중 겹침 투명화와 호버 쓰다듬기가 하나라도 필요한 awake·화면 사용 가능 상태에서만 100ms 일회성 포인터 확인을 공유한다. 겹침 투명화는 동작 줄이기에서 중지하되 쓰다듬기는 유지한다. 호버는 화면 포인터 자체의 이동과 사용자 드래그 상태를 비교해 자동 이동 중에도 포인터 주도 진입은 허용하고, 펫이 정지 포인터 아래로 이동한 경우는 억제한다. 마우스 도망가기 모드에서는 호버 감지와 실행을 모두 차단하지만 클릭 통과와 겹침 투명화는 독립적으로 유지한다. 겹침과 호버 판정은 현재 프레임별 최대 64×64 알파 마스크를 최대 256개까지 캐시해 사용하며 두 기능이 모두 비활성 상태이면 timer를 유지하지 않는다.
- `PetSpeechBubbleWindowController`는 표시 중에만 펫 패널에 붙는 non-activating child panel을 사용한다. 항상 마우스 이벤트를 통과시키고 부모 창 이동을 따르며 현재 프레임의 캐시된 불투명 콘텐츠 경계를 anchor로 삼아 펫별 자동·위·아래 선호 위치, 좌우 오프셋과 간격을 적용한다. 자동 위치는 표시 중 결정한 쪽을 유지하고 화면 경계 때문에 불가능할 때만 반대쪽으로 바꾼다. 꼬리는 고정 높이를 유지한 채 말풍선과 함께 이동하며, 간격은 꼬리 끝과 표시 콘텐츠 사이의 배치 거리로 사용한다. 실제 결과는 현재 화면 visible frame 안으로 보정하고, 좌우 이동이나 화면 경계 보정이 발생하면 꼬리가 펫을 향하도록 기준점을 다시 계산한다. 설정 미리보기와 같은 SwiftUI 렌더러로 테마를 적용하고 말풍선 몸체와 꼬리는 하나의 연속 경로로 그린다.
- Windows 말풍선 XAML Island는 content를 호스트에 연결한 뒤 본체 크기를 측정하고, 연결 전 `DesiredSize`가 0인 경우에도 글자 크기·여백·줄 수 기반의 최소 본체 크기로 복구한다. 계산된 DIP 크기를 HWND DPI에 맞춰 변환해 1px 창이나 본체 클리핑을 방지한다. 본체와 꼬리의 채움·테두리는 하나의 연속 `PathGeometry`로 그려 접합부 내부선을 만들지 않는다.

### Settings

- `AppSettings` Domain 모델과 현재 schema-v11 저장 DTO, 마이그레이션 전용 schema-v1부터 v10 DTO를 분리한다. Windows의 `ActivePetSettingsEditor`는 instance ID를 경계로 추가·선택·별칭·표시·overlay·profile·display order·삭제를 갱신하고 `PetInstanceManager`가 이 목록을 실제 runtime context와 동기화한다.
- 앱 자동 규칙 선택 adapter는 `NSWorkspace.runningApplications`의 일반 앱과 사용자가 표준 파일 선택창에서 고른 `.app`만 검사한다. 이름·아이콘·파일 경로는 선택 UI에서만 사용하고 설정에는 기존 bundle identifier만 저장한다.
- `AppSettingsV4Mapper`가 로컬 이동 범위와 표시 환경을 검증하고, `AppSettingsV5Mapper`가 기존 두 모드의 공통·방향별 이동 애니메이션 참조를 검증하며, `AppSettingsV6Mapper`가 마우스 도망가기 설정과 세 번째 이동 애니메이션을 항목 단위로 검증·복구한다.
- `AppSettingsV7Mapper`는 펫별 말풍선 사용 여부, 주기, 대사와 행동 루틴 참조를 검증하고 잘못된 대사만 항목 단위로 제외한다.
- `AppSettingsV8Mapper`는 말풍선 preset·사용자 지정 색상, 불투명도, 글자 크기, 여백, 모서리와 꼬리 값을 독립 검증하며 낮은 사용자 지정 글자 대비는 읽을 수 있는 검정 또는 흰색으로 복구한다.
- `AppSettingsV9Mapper`는 주기 대사 사용 여부·재생 순서, 행동 전환 정책과 대사별 표시 방식을 검증하며 알 수 없는 enum은 안전한 무작위·닫기·시간 지정 값으로 항목 단위 복구한다.
- `AppSettingsV10Mapper`는 말풍선 선호 위치·좌우 오프셋·간격을 독립 검증하고 잘못된 enum과 수치를 안전한 기본값 또는 허용 범위로 복구한다.
- v1 마이그레이터는 선택 펫의 실제 프레임 사이클을 사용해 유지 시간을 반복 횟수로 변환하고, v2 마이그레이터는 각 펫 프로필에 기본 위치 고정 이동 설정을 추가하며, v3 마이그레이터는 이동 범위·투명도 기본값을 추가한다. v4 마이그레이터는 기존 모드별 단일 이동 모션을 방향 기능이 꺼진 공통 fallback으로 옮기고, v5 마이그레이터는 기본 마우스 도망가기 설정을 추가하며, v6부터 v9까지는 말풍선·테마·독립 주기 정책·상대 배치를 순서대로 추가한다. 전체 순차 변환이 성공한 v10 결과만 원자적으로 기록한다.
- `AppSettingsStore`는 5MiB 상한, 같은 디렉터리 임시 파일과 원자적 교체를 책임진다.
- `AppSettingsSession`은 저장소의 로드·복구·쓰기 상태를 SwiftUI와 `AppCoordinator`에 전달하고 유효한 Domain 설정 변경만 저장한다.
- 손상 파일은 격리하고 기본값으로 복구하며, 미래 스키마 파일은 원본을 보존하고 쓰기를 차단한다.
- 설정 UI는 파일 시스템이나 저장 DTO에 직접 결합하지 않고 Domain 설정을 통해 저장소와 연결한다.
- 말풍선 설정과 편집 시트는 현재 펫의 기본 애니메이션 첫 프레임을 고정 표시하는 공용 배치 미리보기를 사용한다. 미리보기는 실제 테마·상대 위치·간격과 꼬리 보정을 반영하고 자산 로드 실패 시 실행을 중단하지 않고 펫 실루엣으로 복구한다.
- 로그인 시 실행은 `settings.json`에 저장하지 않고 `SMAppService.mainApp` adapter의 실제 등록·승인 상태를 단일 원본으로 사용한다. 아직 시스템 등록 기록이 없어 `.notFound`가 반환된 경우에도 첫 등록을 허용하고, 실제 등록 실패는 `register()` 오류로 안내한다.
- 펫별 이동 설정은 일반·행동 설정과 분리된 `이동` 탭에서 편집한다. 모드 변경과 토글은 즉시 저장하고 연속 슬라이더는 런타임에 즉시 반영하되 조작이 끝날 때 한 번만 저장한다.
- 저장 좌표 복원은 앱 최초 설정 로드에서만 수행한다. 말풍선·행동·자동 규칙 같은 일반 설정 변경은 현재 패널 원점을 유지하고 표시 속성만 적용한다.
- 위치 고정 모드에서는 overlay 적용 후 실제 보정된 좌표와 디스플레이 UUID를 설정 세션에 동기화하고 드래그 완료·디스플레이 구성 변경 시 저장한다. 비고정 모드에서는 최초 기준 위치와 사용자 드래그 위치만 저장하고 자동 이동·화면 보정 좌표는 저장하지 않는다.
- 행동 모드, 수동 선택, 행동 루틴과 자동 규칙을 내장 펫 예약 키 또는 설치 UUID별 `BehaviorProfile`로 저장한다.
- 이동 모드, 속도·거리·반경과 마우스 따라가기·자유 이동·마우스 도망가기 각각의 공통·4방향·선택적 대각선 애니메이션 같은 공유 가능한 이동 설정도 펫별 프로필로 저장한다. 사용자가 드래그한 고정 위치는 앱 오버레이 설정으로 유지하고 자동 이동 중 좌표는 저장하지 않는다.
- 편집 가능한 사용자 펫의 원자적 저장은 같은 설치 UUID와 연결 프로필을 유지한다. 일반 패키지 가져오기는 동일 package ID 여부와 관계없이 새 installation UUID를 만든다.
- 데스크톱 펫 제거는 해당 instance와 전용 profile을 사용자 확인 후 제거하고 installation은 보존한다. installation 삭제는 활성 참조가 없는 경우에만 별도로 수행한다.
- 설치 폴더 누락이나 손상으로 펫을 찾지 못한 경우에는 내장 몽글이로 안전하게 전환하되 연결이 끊긴 행동 설정을 보존한다. 프로필 정리는 앱의 명시적 삭제 이벤트에서만 수행한다.
- 로컬 공유 내보내기는 설치 폴더를 직접 압축하지 않는다. 원본을 다시 검증한 뒤 현재 schema의 `pet.json`과 manifest가 참조하는 미리보기·atlas만 별도 작업 공간에 구성한다. PNG는 이 임시 사본에서만 픽셀 동일성을 검증한 무손실 최적화를 적용하고 원본 SHA-256·최적화기 버전 캐시를 성능 보조로 사용한다. 설정 UI와 분리된 작업에서 재검증·ZIP 왕복 검증을 마친 뒤 목적지에 원자적으로 기록한다.
- 공유 서비스는 내보내기 작성기 앞에서 현재 설치 패키지를 다시 읽고 이름·제작자·버전 검토 결과를 만든다. 사용자가 이미지 자산을 게시하거나 공유할 권한이 있음을 명시적으로 확인하게 하고, 검토 후 메타데이터가 바뀌면 사용자 확인을 무효화한다. 레거시 `license` 문자열은 Domain과 정책 판정에 노출하지 않는다.
- 펫 설정 탭은 내장 펫을 내보내기 대상에서 제외하고, 설치 펫의 공유 검토를 통과한 뒤 검증된 아카이브를 메모리 `FileDocument`로 전환해 SwiftUI `fileExporter`에 전달한다. 명령형 AppKit 저장 패널을 직접 생성하지 않는다.
- 공유 권장 프로필은 로컬 `BehaviorProfile`을 그대로 복사하지 않는다. 설치 UUID, 화면 절대 좌표와 현재 상태를 제거하고 패키지 모션 참조를 다시 검증한 별도 DTO를 사용한다. 새 내보내기는 schema-v7로 말풍선 테마·주기 정책·표시 방식과 상대 배치까지 기록하고 schema-v1부터 v6까지 순차 호환해 읽는다.
- 내보내기와 가져오기는 같은 `RecommendedProfileSummary`를 사용해 행동 루틴의 단계, 자동 규칙의 조건·우선순위, 모든 이동 값과 방향별 모션 연결을 보여준다.
- 가져오기는 패키지 publish와 새 instance·profile의 settings 저장을 하나의 사용자 transaction으로 묶는다. 기본 또는 권장 프로필의 편집 가능한 로컬 사본을 새 instance에 연결하며 settings 저장이 실패하면 새 installation을 제거하고 이전 선택을 복원한다.
- schema-v4는 schema-v3 overlay에 기본 투명도, 마우스 겹침 투명도와 이동 범위를 추가한다. 이동 범위의 디스플레이 UUID와 정규화 영역은 로컬 전용이며 공유 권장 프로필로 변환하지 않는다.
- schema-v5는 schema-v4의 모드별 단일 이동 모션을 공통 fallback, 방향별 사용 여부와 명시적인 8방향 모션 필드로 확장한다.
- schema-v6는 네 번째 `cursorAvoiding` 모드, 평상시 행동, 감지 거리·도망 속도와 독립 방향 애니메이션을 추가한다.

### MenuBar

- AppKit `NSStatusItem`을 사용해 현재 펫 이름, 펫 깨우기·재우기, 클릭 통과, 현재 화면으로 가져오기, 설정 열기와 앱 종료를 제공한다.
- 현재 펫 이름과 클릭 통과 체크 상태는 `PetLibrarySession`과 `AppSettingsSession`의 값을 반영하며 상태 메뉴 전용 설정을 만들지 않는다.
- 현재 화면으로 가져오기는 메뉴를 선택한 시점의 포인터가 있는 디스플레이의 기본 우하단 위치로 펫을 옮기고 명시적인 사용자 기준 위치로 저장한다.
- 펫 창이 숨겨지거나 클릭 통과 상태여도 복구 경로를 유지한다.
- Dock 아이콘을 표시하지 않는 agent-style 앱 구성을 사용한다.

## 1단계 경계

1단계에서는 오버레이 아키텍처만 검증한다.

- 교체 가능한 투명 PNG 한 장을 표시한다.
- 깨우기, 재우기와 드래그 상태는 실행 중 메모리에서 관리한다.
- 정식 프레임 스케줄러, WebP 아틀라스, 펫 패키지 로더는 2단계에서 추가한다.
- 클릭 통과와 사용자 설정 영구 저장은 설정 UI 단계에서 추가한다.

## 핵심 모델 분리

- `PetDefinition`: 설치된 캐릭터와 사용 가능한 모션 데이터
- `PetInstance`: 화면 위치, 크기와 현재 선택 펫
- `BehaviorProfile`: 특정 내장 펫 또는 설치 UUID에 연결된 모드, 행동 루틴과 자동 규칙
- `PetPresentation`: 화면 표시, 사용자에 의한 숨김, 시스템에 의한 일시 중지
- `BehaviorMode`: 자동 또는 수동 행동 결정 방식
- `BehaviorSequence`: 시간에 따라 재생할 모션 목록
- `ActivitySnapshot`: 자동 행동 판단에 필요한 최소 시스템 상태

1.1.0부터 여러 `PetInstance`를 동시에 표시하며 각 인스턴스는 독립 설정과 런타임을 가진다. 설치 패키지 정의와 디코딩 알파 자원, 전역 환경 관찰만 안전하게 공유한다.

## 의존성 규칙

```text
SwiftUI / AppKit / File System / macOS APIs
                    ↓
         Adapter와 저장소 구현
                    ↓
             Domain 모델
```

- Domain에서 상위 프레임워크 방향으로 의존하지 않는다.
- 시스템 감지기는 런타임이나 UI를 직접 변경하지 않는다.
- UI는 파일 시스템에 직접 쓰지 않고 저장소 인터페이스를 사용한다.
- 설정 스키마와 펫 패키지 스키마에는 각각 독립적인 버전 번호를 둔다.
- 시간 기반 로직에는 주입 가능한 monotonic clock을 사용한다.

## 저장 구조

SwiftData나 Core Data를 사용하지 않고 JSON 설정과 파일 기반 펫 라이브러리로 시작한다.

```text
~/Library/Application Support/MonglePet/
├── Library/
│   └── <installation-uuid>/
│       ├── pet.json
│       ├── preview.png
│       └── assets/
└── settings.json
```

- 설정 저장은 임시 파일 작성 후 교체하는 원자적 방식을 사용한다.
- `settings.json`에는 명시적인 `schemaVersion`을 둔다.
- 손상된 설정은 `settings.corrupt-<UUID>.json`으로 격리하고 안전한 기본값으로 복구한다.
- 현재 앱보다 새로운 설정 스키마는 원본 보존을 위해 해당 실행의 저장을 차단한다.
- 패키지 원본이 아니라 검증 후 앱 라이브러리로 복사한 파일을 재생한다.

---

문서 상태: draft
마지막 갱신: 2026-08-13
