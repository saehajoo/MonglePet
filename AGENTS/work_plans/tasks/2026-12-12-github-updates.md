# GitHub 기반 앱 업데이트

- 상태: in_progress (2026-12-12)
- 목표: GitHub에 플랫폼별 버전 정보를 게시하고 시작 시와 일반 설정에서 확인한다. 사용자가 승인하면 macOS 업데이트를 설치하고 재실행한다.
- 제외: 메이플룸 서버 변경, Windows 소스 작업, 무인 설치, 기존 Preview 교체 및 새 버전 발행
- 열린 질문: 없음

## 공통 계약
- [x] 채널·버전 비교·서명·배포 순서와 개인정보 경계를 정한다.
## macOS
- [x] Sparkle 2, 설정과 시작 흐름을 연결한다. 배포 파일 서명과 피드 생성 경로를 준비한다.
- [x] 단위·빌드·격리 UI·업데이트 시험 결과와 한계를 기록한다.
## Windows
- [x] 다음 Windows 환경을 위한 설치기·버전 정보·검증 인계를 남긴다.
## 플랫폼 동등성
- [ ] Windows 구현 및 양쪽 실제 업그레이드와 데이터 보존 QA

## 2026-12-12 진행 기록

- D-141로 GitHub raw의 플랫폼별 서명 정보와 GitHub Releases를 선택했다. macOS 1.11.0 (22) 후보에 Sparkle 2.10.1을 고정했다. 설정 schema-v17과 펫 규격은 유지한다.
- Debug와 Universal Release 빌드, 단위 609개 및 일반 설정 UI 1개 통과. 외부 WebP fixture가 필요한 단위 1개는 건너뛰었다.
- 별도 bundle ID·임시 키·루프백 서버를 사용하는 시험 사본에서 시작 확인, 나중에, 자동 확인 끄기, 수동 확인을 시험했다. 불완전한 코드서명으로 교체가 차단되어 Preview 패키징에 ad-hoc 서명을 추가했다. 이후 다운로드와 실제 교체·재실행(빌드 22 → 23), 자동 확인 OFF 보존과 최신 상태를 확인했다.
- 배포용 키체인 계정으로 서명한 시험 ZIP과 피드를 공개 키로 검증했다. 잘못된 플랫폼·태그와 ZIP·XML 각 1바이트 변조를 차단했다. 압축을 다시 푼 Universal 앱과 중첩 도우미 서명도 통과했다.
- [Windows 인계](../../guides/WINDOWS_GITHUB_UPDATES_HANDOFF.md)와 [배포 절차](../../../apps/macos/DISTRIBUTION.md)를 작성했다. Windows 소스, 사용자 앱·라이브러리와 공개 릴리스는 변경하지 않았다.

## 남은 검증

실제 Pre-release 게시에 따른 Actions 실행, 공개 ZIP 간 업데이트와 기존 데이터 보존, 오프라인·다운로드 취소·편집 중 보류와 저장 실패의 실제 UI, Intel 실기 및 Windows 구현·검증은 남아 있다. Apple Developer ID 서명·공증은 이번 Preview 범위에서 제외한다.
