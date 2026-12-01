# Crop Defense 09 전투 계측

GPU 실행 로그의 `CROP09_TELEMETRY ` 접두사 뒤에 판별 JSON 사건이 기록됩니다. 프레임을 고정한 자동 실행은 자동으로 계측을 시작합니다. 일반 Windows 실행에서는 `-cropTelemetry`로 켤 수 있습니다. 실시간 프레임 성능 측정에서는 상세 전투 계측이 기본적으로 꺼집니다.

공통 작업공간에서는 Framework 02 정책 2.0.0의 `QualityGate/adapters/telemetry.py`를 사용합니다. Unity 원본 ZIP을 독립 폴더에 풀면 동일 바이트를 보존한 `Tools/Support/telemetry.py`가 대신 로드됩니다. 배포된 복사본의 SHA-256은 `8d1338ba01723c07a75716ff4ae31401406ddf8af54a24d36c4e558963d042b5`입니다.

- `START`와 `END`가 판의 범위와 수집 종료를 정의합니다. `WIN`이나 `LOSS` 이전에 종료된 판은 원본에 남으며 게이트 입력에서 에러를 냅니다. `match`는 같은 실행 안의 독립 판 번호입니다.
- `CAP`은 전투 시계 0.5초마다, 양끝, 상태 전환과 관측된 아군 생존 수 변경에 남습니다. Framework 변환은 같은 60Hz 틱의 최종 상태를 적용합니다. 사망과 충원이 한 틱에 일어나면 그 사이의 상태가 표본에 없을 수 있으며 해당 구간의 적분 시간은 0초입니다. `PHASE`는 일시정지와 재개의 전투 시계 및 UTC를 기록합니다. 전역 정지 동안 전투 시계의 경과는 0초입니다.
- `JOB`은 고유 ID의 `READY`, 최초 `BLOCKED`, `REASON_CHANGED`, `DEPLOYED`, `CANCELLED`를 남깁니다. 생산 완료 당시와 실제 출격 때 단계가 다를 수 있습니다. 앞선 job의 출격 실패로 동일 틱에 배출되지 못한 대기열은 그 실패 원인을 공유합니다. 개별 밭 정지는 `PLOT_PAUSED`로 관측합니다. 교체·결과·재시작은 대기 job을 각각 명시적으로 종결합니다. Framework 적분기는 첫 원인별로 집계하며 현 원인별 구간은 변환 결과의 보조 집계에서 확인할 수 있습니다.
- `ECONOMY`의 지출, 지급, 잔액을 변환 시 스냅샷과 검산합니다. `DECISION`은 자동 정책이 계획한 명령을 기록합니다. `slot=-1`은 정책이 행동을 제안하지 않은 조회입니다. 최종 동작은 성공한 원장 사건과 비교합니다.
- `FRAME`은 0.5초 고정 전투 시계 스냅샷입니다. `beds` 배열은 밭 순서로 [작물, 1부터 시작하는 단계, 진행률, 해금, 완료 대기, 밭 정지, 우선순위, 현재 잎새로 가능한 파종 또는 교체 작물 비트마스크, 성장의 비용 충족]입니다. `pawns` 행은 [ID, 종류, 적 여부, 발 X, 발 Y, HP, 몸체 반경, 모션 상태, 목표 ID, 조준 ID, 공격 슬롯, 다음 위치 X, 다음 위치 Y, 대기 X, 대기 Y, 출처 공세, 기지 조준, 좌향, 이동 목표 X, 이동 목표 Y, 돌진 여부]입니다. 작물별 `crop_impact`는 [가한 피해, 받은 피해, 고유 능력 기여량, 발동 수, 사망 수]입니다. 작물 0–3은 감자, 당근, 밀, 고추입니다.
- `CUE`는 출격, 적 등장, 피해, 사망, 기지 타격, 주요 공세, 보스 예고·범위·타격과 고유 능력 사건을 기록합니다. 보스 예고·충돌·타격은 `action_id`로 연결합니다. 표본 전선은 살아 있는 아군의 x90과 적군 x10입니다. 밀집 지표는 아군 전방 제한에서 1 월드 단위 내의 병력 표본과 전체 표본의 비입니다. 교전·선택 기회는 0.5초 관측 해상도의 근사값입니다. 선택 기회는 재화와 밭이 허용하는 파종·성장·교체를 세며 UI 선택, 성장 연타 제한, 플레이어 판단을 대변하지 않습니다.

전투 로그에서 단일 정상 GPU 판을 변환하는 예시입니다. `--check` 실행에는 실제 Finalize 환경 변수가 필요합니다. 수동 변환은 `--output`과 실제 아티팩트 및 규칙 해시를 사용합니다.

정상 전략 체크의 결과와 원본 로그는 한 attempt에 있습니다. `raw_log`는 attempt 상대 경로이고 `raw_log_sha256`은 원본 전체 해시입니다. 검토 첨부 `strategy_a.evidence.json` 및 `strategy_b.evidence.json`이 연결하는 `Review/*-outcome.json`은 원본에서 계산한 수치와 최소 시간 표본을 담습니다.

```powershell
python -B Tools/convert_crop09_telemetry.py <Player.log> --match 1 --scenario wide --input-policy wide --seed 0 --environment GPU_D3D11_1920x1080_FIXED_60HZ --check strategy_a
```

독립 C# 진단의 원본과 비교표는 아래 순서로 만듭니다. 빌드와 결과는 검증 대상 후보 폴더 밖에 놓습니다.

```powershell
dotnet run -c Release --project Tools/Balance08 --artifacts-path <external-build-dir> -- <pinned-Rules.json> <outcomes.json> wide,line,rush,focus,adapt,adapt-static,carrot,wheat,empty <match.ndjson>
python -B Tools/summarize_crop09_diagnostics.py <outcomes.json> <match.ndjson> <pinned-Rules.json> <external-summary-dir>
```

진단 변형 0–2는 난수 시드와 별개인 결정적 입력 정책 변형입니다. 정적·적응 대조는 같은 변형의 교체 제안 직전까지 성공한 관리 명령을 비교합니다. 구간 기여량은 공세 시작부터 다음 공세 시작까지의 스냅샷 차이입니다. 5공세의 첫 40초 아군 손실은 별도 사건 창에서 적분 없이 셉니다. 적 출처 공세는 원본 유닛 표본에서 확인할 수 있습니다. 진단에는 Unity 실제 입력·GPU·오디오 확인이 포함되지 않습니다.

고정된 08 격리 진단의 `balance08-observed.json`을 `--baseline-observed`로 전달하면 `Comparison08-09.csv`를 추가합니다. 해당 표의 08 기준은 틱별 준비 대기 표본입니다. 08 보관 GPU 실경기에서 연속 포화와 생산 대기 시간은 여전히 UNKNOWN입니다.
