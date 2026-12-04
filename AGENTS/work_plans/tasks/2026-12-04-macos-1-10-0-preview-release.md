# macOS 1.10.0 공통 이동 범위 Preview 릴리스

- 상태: completed
- 생성일 / 마지막 갱신: 2026-12-04

## 목표와 결정

공통 이동 범위·알파 판정·설정 UX 개선을 macOS 1.10.0 (21) Preview로 배포한다. 새 기능과 schema-v17을 포함하므로 minor 버전을 올린다. 사용자가 GitHub Release 게시를 승인했다. 기존 미서명·미공증 Universal ZIP 경로를 사용하고 기존 릴리스는 보존한다.

## 작업 순서

### 공통 계약
- [x] 기존 D-139·D-140 및 schema-v17 계약을 유지한다. 패키지 규격은 변경하지 않는다.

### macOS
- [x] 버전과 버전 테스트를 1.10.0 (21)로 올린다.
- [x] 이 개인 Mac에서 전체 단위 테스트·관련 UI 테스트와 Debug 빌드를 검증한다.
- [x] 소스를 커밋·푸시하고 깨끗한 커밋에서 Universal Release ZIP·SHA-256·manifest를 만든다.
- [x] 압축 해제본의 버전·아키텍처·실제 격리 실행과 기존 사용자 데이터 보존을 확인한다.
- [x] macos-v1.10.0-preview.1 Pre-release를 게시하고 원격 자산·태그를 검증한다.
- [x] 배포·다운로드·플랫폼 현황 문서를 갱신하고 푸시한다.

### Windows / 플랫폼 동등성
- [x] WINDOWS_MOVEMENT_BOUNDARY_HANDOFF.md의 별도 Windows 구현 인계를 유지한다.
- [ ] Windows 구현·실제 QA와 플랫폼 교차 검증 (이번 macOS 릴리스 범위 밖).

## 검증과 제한

Xcode 26.6 (17F113), macOS 26.5.2 (25F84)에서 직접 검증한다. 기존 다른 Mac의 Xcode 27 결과와 구분한다. 앱의 --ui-testing 계열 인자는 설정·라이브러리를 임시 디렉터리로 격리한다. 사용자 Application Support 파일은 변경하지 않는다. 다중 모니터 연결 해제/재연결과 Intel 실기 QA는 미검증으로 남긴다. schema-v17 저장 후 이전 앱으로 다운그레이드하면 미래 스키마 보호로 설정 쓰기가 제한될 수 있다.

## 진행 로그

- 2026-12-04: main a060c3e에서 시작. 개인 GitHub saehajoo의 게시 권한과 기존 1.9.1 (20) 릴리스를 확인했다. Developer ID 인증서는 있으나 이번 범위는 기존 미서명 Preview 경로이며 공증 인증은 검증하지 않았다.
- 2026-12-04: 이 Mac의 전체 단위 테스트 606 통과·선택형 WebP fixture 1 skip·0 실패. Preview ZIP에 LICENSE·NOTICE·ASSET_LICENSE·THIRD_PARTY_NOTICES를 동봉하도록 포장 스크립트를 보완했다. 앱 동작 변경은 없다. zsh 문법 검사를 통과했다.
- 2026-12-04: 코드 서명 없는 Debug 빌드 성공. 신규 이동 범위 UI 2개는 통과했다. 추가 설정 탐색 UI는 내장 펫 기본 마우스 도망가기 모드에서 숨겨지는 쓰다듬기 선택기를 기대해 실패했다. 앱 규칙에 맞춰 테스트가 먼저 마우스 따라가기 모드를 선택하도록 수정하고 해당 테스트를 재실행한다. 실제 사용자 데이터 2파일의 SHA-256은 시작 시점과 동일하다.
- 2026-12-04: 수정한 설정 탐색 UI 재검증 성공(18.248초). 관련 UI 총 3개 최종 통과. Debug 빌드, 단위 테스트 및 포장 스크립트 문법 검증 완료. Release 산출물 검증은 다음 단계다.
- 2026-12-04: 소스 `00b45e3b13af4897e25759cd04222fadb47cde16`을 푸시하고 깨끗한 main에서 Universal Release 빌드 성공. ZIP 압축 무결성과 Info.plist 버전/빌드/Bundle ID/macOS 14, arm64·x86_64, 라이선스 4개 원문 일치를 확인했다.
- 2026-12-04: ZIP 추출본을 --ui-testing-open-settings 및 120초 QA 종료 옵션으로 실행했다. 실제 화면에서 1.10.0 (21), 기본 몽글이, 이동 설정과 공통 범위 켜기/끄기·개별 범위 복원을 확인했다. QA 타이머로 exit 0 종료. 기존 사용자 데이터 2파일 SHA-256 동일.
- 2026-12-04: annotated tag와 Pre-release 게시 완료. 원격 세 자산을 재다운로드해 로컬과 바이트 단위 일치, 태그의 peeled commit과 manifest 일치, 게시 상태 isDraft=false/isPrerelease=true 확인.

## 완료 결과

- 릴리스: https://github.com/saehajoo/MonglePet/releases/tag/macos-v1.10.0-preview.1
- 소스: `00b45e3b13af4897e25759cd04222fadb47cde16`
- ZIP: `MonglePet-1.10.0-build.21-preview.zip`, 11,793,817 bytes
- SHA-256: `cf443b4d849436130ae3b94dac7cc4976ca01c049dbfc4e0b8c0c4c0a28157ff`
- 채널: Developer ID 미서명·Apple 미공증, 제한된 테스터용
- 검증 로그/xcresult: `/tmp/MonglePet-1.10.0-QA/` (로컬, Git 제외). unit.log, ui.log, ui-retry.log, debug.log, release-build.log, release-launch.log. 초기 UI 실패와 수정 후 성공을 구분해 보존했다.
- 단위 테스트: `xcodebuild ... -configuration Debug -destination 'platform=macOS' CODE_SIGN_IDENTITY=- CODE_SIGNING_ALLOWED=YES test -only-testing:MonglePetTests`
- UI: `testGlobalMovementBoundaryCanBeToggledAndPreviewed`, `testMovementBoundaryMarginsApplyAndHelp`, `testSelectedPetSettingsAreSplitIntoNativeSidebarDestinations`
- Release: `SOURCE_PACKAGES_DIR=/tmp/MonglePet-1.10.0-QA/DerivedData/SourcePackages apps/macos/Scripts/build-preview-zip.zsh`

## 미검증 / 후속

실제 Applications 교체 설치와 사용자 기존 저장소를 직접 마이그레이션하는 실행은 하지 않았다. 격리 실행과 기존 데이터 해시 보존을 확인했으며 마이그레이션은 자동 테스트 범위에서 검증했다. 다중 모니터 재연결·Intel 실기·Windows 동등성·서명/공증 DMG·별도 웹사이트 반영은 후속이다. 이 계획의 completed는 macOS Preview 게시 범위에 한정한다.
