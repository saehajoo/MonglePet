# Windows 1.10.0 공통 이동 범위 Preview 릴리스

## 상태

- 상태: done
- 생성일 / 마지막 갱신: 2026-12-04
- 기능 기준: `734ac6e703d96d93f2a3bbdb4561ed3fd0bba70d` (main)
- 게시 상태: 사용자 승인 후 GitHub Pre-release 게시 및 원격 검증 완료.

## 목표와 범위

사용자가 격리 QA와 설치된 앱에서 확인한 Windows 변경을 `1.10.0.25` Preview 후보로 준비한다. 공통 이동 범위와 schema-v17을 포함하므로 minor 버전 `1.10.0`, 기존 Windows 빌드 24 다음인 25를 사용한다. 예정 태그는 `windows-v1.10.0-preview.1`, 제목은 `MonglePet Windows 1.10.0 Preview 1`이다.

기존 x64 self-contained EXE/Inno Setup 경로를 사용한다. 기존 사용자 데이터와 이전 릴리스 자산을 보존하고 로컬 백업 후 설치 업데이트를 검증한다. macOS 소스·공통 package format·제작자 설정 schema-v12·서명 방식·자동 업데이트는 변경하지 않는다.

## 작업 순서

### Windows 준비

- [x] 최신 main·기존 Windows 태그와 버전 규칙 확인
- [x] 앱·Assembly/File·패키지 버전과 배포 계약 테스트를 1.10.0.25로 갱신
- [x] 배포 계약 테스트 → 전체 Debug/Release 테스트·빌드
- [x] x64 설치기·SHA256SUMS 생성, 버전·자산 구성 검증
- [x] 새 버전 격리 네이티브 UI 검증과 원본 데이터 보존
- [x] 데이터/설치본 백업 후 업데이트 설치·파일 일치·실행·데이터 보존 검증
- [x] 릴리스 노트와 검증 결과를 사용자에게 제시

### 게시 (사용자 승인 완료)

- [x] 게시 대상 소스 커밋과 최종 산출물 확정
- [x] 태그·GitHub Pre-release·설치기/체크섬 게시
- [x] 원격 자산 재다운로드·digest·태그 대상·Pre-release 상태 검증
- [x] 배포 현황/다운로드 인계 문서 갱신

## 검증과 제한

Debug·Release 각 396개 및 네이티브 통합 54개는 기능 기준 커밋에서 통과했다. 이번에는 버전을 올린 후보의 결과를 별도로 기록한다. 실제 혼합 DPI·모니터 재연결·키보드/Narrator·OS 애니메이션 감소 전환·장시간 성능·macOS 교차 호환은 미완료로 유지한다. Windows 11 25H2 build 26200 이상·x64이며 미서명 Preview다. schema-v17 데이터는 구버전 앱의 미래 스키마 쓰기 보호 대상이므로 이전 버전으로 복귀할 때는 이번 백업을 보존해야 한다.

## 진행 로그

- 2026-12-04: 사용자 요청에 따라 버전·Preview 준비 시작. 원격 main과 로컬 기능 커밋이 일치하고 작업 트리는 깨끗했다. 이전 릴리스 `windows-v1.9.2-preview.1`을 유지한다.

- 2026-12-04: 배포 계약 9개, Debug·Release 전체 단위 각 396개(27/82/30/107/113/37), 두 구성 빌드 경고·오류 0. 로그는 `build/windows-1.10.0-preview/{Debug,Release}-{build,test}.log`에 보존했다.
- 2026-12-04: 준비 소스를 로컬 커밋 `687ecb8729287c1a997092ab178c09c3785b83bb`으로 고정하고 깨끗한 작업 트리에서 최종 publish를 수행했다. EXE 버전 `1.10.0.25`, ProductVersion `1.10.0+687ecb8729287c1a997092ab178c09c3785b83bb`, PE machine `8664`(x64), unpackaged 출력의 AppxManifest 부재를 확인했다. 최초 커밋 전 후보는 `build/windows-1.10.0-preview/preliminary/`에 보관하고 게시 대상에서 제외한다.
- 2026-12-04: 최종 publish 격리 네이티브 검사 54개 모두 통과. 첫 후보에서도 54개 통과했다. 원본 데이터 84파일의 해시는 QA 전후 동일하다. 정상 종료 후 기존 데이터 84파일·설치본 556파일 백업과 각 SHA-256 검증을 완료했다.

- 2026-12-04: 최종 설치기는 65,346,360 bytes, SHA-256 `D98B1A19153C6EF13338150C711A6C4F01D28C407C58B34E0FF10FE5FD5C4735`, 서명 상태 `NotSigned`다. `SHA256SUMS.txt`는 108 bytes이며 설치기 hash/파일명과 일치한다. 이전 `1.9.2.24` 설치기의 hash는 기존 게시 기록과 동일하다.
- 2026-12-04: 최종 설치기 업데이트 exit 0, publish 554파일과 설치 파일의 SHA-256 일치, 버전/소스 커밋 일치와 응답을 확인했다. 설치 전후·첫 실행 후 기존 사용자 데이터 84파일 모두 byte hash가 같고 schema-v17·펫 4개·프로필 5개를 유지한다. 새 버전 설치 앱은 실행해 두었다. 로그/결과: `build/windows-1.10.0-preview/install.log`, `installation-verification.json`.

## 게시 결과

- 소스/태그 대상: `687ecb8729287c1a997092ab178c09c3785b83bb` (원격 태그의 peeled commit 일치)
- 제목: `MonglePet Windows 1.10.0 Preview 1`
- 태그: `windows-v1.10.0-preview.1` (annotated tag)
- 채널: GitHub Pre-release, x64 미서명 EXE
- 설치기: `dist/windows-exe/1.10.0.25/MonglePet-Windows-1.10.0.25-x64-Setup.exe`
- 체크섬: `dist/windows-exe/1.10.0.25/SHA256SUMS.txt`
- 릴리스 노트: `apps/windows/distribution/releases/1.10.0-preview.1.md`
- 백업: `build/windows-1.10.0-preview/backup/user-data`, `backup/installed-app`
- 릴리스: https://github.com/saehajoo/MonglePet/releases/tag/windows-v1.10.0-preview.1
- 공개 상태: `isDraft=false`, `isPrerelease=true`. 이전 릴리스는 보존했다. 다운로드 인계 문서는 갱신했으며 별도 웹사이트의 운영 배포는 수행하지 않았다.

## 원격 게시 검증 (2026-12-04)

사용자 승인 후 준비/검증 커밋을 main에 푸시하고 annotated tag를 게시했다. 릴리스에 설치기·체크섬을 업로드한 뒤 Pre-release로 공개했다. 원격 tag object는 `f6cff560e290986eca118db582ea0a4637e49928`, peeled commit은 빌드 소스 `687ecb8729287c1a997092ab178c09c3785b83bb`과 같다. 릴리스 노트도 저장소 파일과 일치한다.

- 설치기: 65,346,360 bytes, SHA-256 `D98B1A19153C6EF13338150C711A6C4F01D28C407C58B34E0FF10FE5FD5C4735`
- 체크섬 파일: 108 bytes, SHA-256 `3DF4EBD2BAF86CD5434BB9DC8D607A4E7CB472076C7541180772EE260BDD77D6`
- 게시된 두 자산을 다시 내려받아 크기·SHA-256이 로컬 최종본과 같음을 확인했다. 증거는 `build/windows-1.10.0-preview/remote-verification/`, `remote-asset-verification.json`, `remote-release-verification.json`에 보존했다.
- 이 계획의 done은 Windows Preview 게시 범위에 한정한다. 플랫폼 동등성·미검증 실제 QA는 완료로 바꾸지 않는다.
