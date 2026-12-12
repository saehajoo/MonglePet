# Windows 1.11.0 Preview 1 게시

2026-12-12 · done · 사용자 승인 후 게시 및 원격 검증 완료

## 범위

- [x] 공통 D-141·D-142, macOS 1.11.0 기준과 [격리 교체 시험](2026-12-12-windows-github-updates.md) 확인
- [x] Windows 종료 취소와 시간 초과 분리, 설치 보류와 다운로드 재시도 검증
- [x] 1.11.0.26 배포 계약, Debug·Release 빌드 및 테스트, 서명 키 점검
- [x] x64 EXE·체크섬·서명 목록 생성 후 격리 후보 검증
- [x] 설치본 및 데이터 백업, 업데이트 설치, 앱·설정·펫 복원 대조
- [x] [릴리스 노트](../../../apps/windows/distribution/releases/1.11.0-preview.1.md), 문서와 main 동기화

기존 공개 빌드 25 다음인 26을 첫 권장 버전으로 게시했다. 앞서 사용한 26·27은 임시 키를 사용한 시험 빌드다. macOS, 설정 schema-v17과 패키지 형식을 유지한다.

## 검증 로그

- 최종 Debug·Release 빌드 경고·오류 0건, 전체 단위 테스트 각각 412건 통과. Activity 27, Core 93, Packages 30, PetLibrary 107, Settings 113, Shell 42.
- 기존 main `e272e41`에서 시작했다. Windows 운영 키를 내보내지 않고 키 정책·공개 키·임의 데이터 서명과 검증을 확인했다. 키 분실 시 게시 중단과 전환 절차는 [배포 문서](../../../apps/windows/distribution/README.md)에 기록했다.
- 다운로드 및 배포 계약 14건을 통과했다. 복사 중 취소와 네트워크 실패 후 파일 정리·재시도를 포함한다. 별도 로컬 시험에서 실제 PreviewUpdater 소스에 모의 응답·창·설치기를 연결했다. 연결 실패, 시간 초과, 취소, 재시도, 설치 보류, 설치기 대기 중 정상 종료 6건 통과. 종료 시 시간 초과 문구가 남지 않았고 중복 Dispose도 안전하게 끝났다.

- 최종 publish에서 격리된 WinUI 네이티브 검사 60건이 통과했다. 이동 범위 초안과 편집 작업이 남으면 설치 및 종료 요청을 보류했다. 시험용 설정 파일을 읽기 전용 공유로 열어 실제 저장 실패를 유도하고, 쓰기 차단 중 설치 보류와 저장 재시도 성공 후 설치 가능 상태를 확인했다.
- 기존 1.10.0.25를 정상 종료하고 앱 556개·데이터 105개 파일을 `build/windows-1.11.0-preview/backup/`에 복사해 SHA-256을 대조했다. Git 추적 대상에서 제외한다.
- 기존 사용자 경로에 로컬 후보 설치기를 직접 실행했다. 종료 코드 0, 배포 파일 554개 모두 일치, 실제 앱 버전 `1.11.0.26`, 프로세스 1개 응답, 첫 조회 종료 시각 기록, 확인 시점의 앱 오류 0건. 설치 전후 및 재실행 후 설정·라이브러리 84개와 캐시 21개 파일의 해시가 유지됐다. schema-v17, 활성 펫 5개, 프로필 6개 및 로그인 시작·URL 연결 등록도 일치했다.
- 게시 전 공개 목록은 HTTP 404를 반환했고 게시 후 HTTP 200을 확인했다. 실제 인터넷 단절·장시간 절전 복귀·별도 Windows 계정과 재로그인, 최종 후보에서 이후 공개 버전으로의 교체는 미검증이다. 네트워크 오류 시험은 모의 전송을 사용했다.

## 게시한 파일

태그는 `windows-v1.11.0-preview.1`이며 대상 소스는 `d0cbef6d75ea777b2047f6b258f7b67bcd830451`이다. 문서 후속 커밋과 구분한다. 앱은 x64 self-contained EXE이며 설치기 자체의 Authenticode는 미적용이다. 운영 키로 서명한 목록을 앱 공개 키로 다시 검증했다. 첫 권장 배포로 `minimumRequiredAppBuild=0`이다.

| 로컬 파일 (`dist/windows-exe/1.11.0.26/`) | 바이트 | SHA-256 |
| --- | ---: | --- |
| `MonglePet-Windows-1.11.0.26-x64-Setup.exe` | 65,375,945 | `FE3E0271A1A50FB0DD149B4730734BC0E4E9EDA41586B653FDDE0D5953538328` |
| `SHA256SUMS.txt` | 108 | `26B2585F2361F5ACE5772F815B4DB0B001E6654BB8708A7CF7CA8F7B109D9D27` |
| `latest.json` | 2,429 | `0C581646361DB3612F1924366AD7259E7228D798B8ACED09EB4BF33FA510C7DE` |

## 게시 결과

- [x] 태그와 GitHub Pre-release 게시, 원격 자산·목록 검증
- [릴리스](https://github.com/saehajoo/MonglePet/releases/tag/windows-v1.11.0-preview.1)를 2026-12-12 한국 시각 19시 44분에 공개했다. 초안과 공개 상태에서 릴리스 노트와 세 자산의 크기·digest를 대조했다. 원격 annotated tag 대상은 `d0cbef6`이며 공개 상태는 `isDraft=false`, `isPrerelease=true`다.
- 세 자산을 인증 없이 다시 내려받았다. 위 SHA-256, 체크섬 본문과 로컬 원본이 일치했다. 배포 검증기로 공개 키 서명, 태그, 필수 하한, 설치기 크기와 해시를 확인했다.
- [GitHub Actions](https://github.com/saehajoo/MonglePet/actions/runs/48964779404)가 원격 파일을 검증하고 `9738b08`에서 [서명 목록](https://raw.githubusercontent.com/saehajoo/MonglePet/main/updates/windows/latest.json)을 게시했다. identity와 gzip 요청 모두 HTTP 200이며 디코딩한 응답이 릴리스 자산과 일치했다.
- 설치된 앱의 Core와 Shell을 사용하는 별도 검사에서 공개 목록을 조회했다. 버전 입력 1.10.0.25는 권장, 설치본 1.11.0.26은 최신으로 판정했다. 실제 1.10에는 업데이터가 없으므로 최초 직접 설치가 필요하다. 앱의 다운로드 경로로 원격 설치기를 받아 실행 직전 검증까지 통과하고 임시 파일을 정리했다. 설치본은 교체하지 않았다.

## 후속 QA
- [ ] 공개 버전 간 설치 및 플랫폼 동등성 QA
