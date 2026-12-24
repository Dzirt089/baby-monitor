# Pairing Threat Model (004)

**Статус**: living document (004 + 006 phase 2 + 005 phase 2 signaling/media + v0.7.8: обновления,
локальный ИИ плача, signaling v2, special access, диагностика, backup/D2D) | **Дата**: 2026-11-08,
актуализировано 2026-12-24 (v0.7.8, `main` 0d73106)

## Assets

- Долгосрочные private identity keys (ECDSA P-256) — только в Android Keystore.
- Одноразовый pairing token (256-bit) — в QR Child, живёт <= 5 минут.
- Эфемерные ECDH private keys — только в памяти процесса.
- Общий shared secret / verification code / будущий session key.
- Trusted devices list (публичные identity + fingerprint + роль).
- **Подписанный APK обновления и его сертификат подписи** (trust anchor автообновления;
  SHA-256 сертификата закреплён в `vars.RELEASE_SIGNING_CERT_SHA256` и сверяется с установленным
  приложением), `update-manifest.json` (не подписан: versionCode/versionName/sha256/sizeBytes),
  `update-manifest.json` и APK выдаются публичным GitHub Releases.
- **Локальная модель ИИ плача** (`Assets/cry_yamnet_int8.onnx`, `cry_labels.txt`, SHA-256 в
  `CryModelAssets` и guard-тесте `CryModelAssetTests`) и нативные библиотеки ONNX Runtime в APK.
- **Локальные настройки/состояние:** `SharedPreferences` (`babymonitor_security` — trusted store;
  `babymonitor_ui` — настройки чувствительности/ИИ/обучения; `babymonitor_updates` — автообновление
  и статус установки), кэш APK обновления во внутреннем `CacheDir/updates`.
- **Диагностический отчёт** (копируется в буфер обмена по явному действию пользователя; не содержит
  fingerprint/IP/sessionId/аудио/секретов по `DiagnosticsReportBuilder` и тестам).
- **Специальные доступы ОС:** `ACCESS_NOTIFICATION_POLICY` (обход DND каналом тревоги Parent) и
  `USE_FULL_SCREEN_INTENT` (full-screen alarm), выдаются/отзываются пользователем в системных
  настройках.

## Trust boundaries

- LAN считается недоверенной: любой может видеть mDNS/сетевой трафик, подменять сервисы,
  пытаться MITM.
- QR — out-of-band доверенный канал (физический экран), но сам по себе может быть сфотографирован.
- Android Keystore — доверенный hardware/OS boundary для private keys.
- Пользователь — доверенный арбитр verification code (сравнивает визуально).
- **GitHub Releases / интернет** — недоверенная сеть: HTTPS с системным trust; финальный хост после
  redirect — точный allowlist (`github.com`, `objects.githubusercontent.com`,
  `release-assets.githubusercontent.com`, только HTTPS). Manifest не подписан; trust anchor —
  подпись APK и совпадение сертификата с установленным приложением.
- **Android ОС и другие приложения:** приватные `SharedPreferences`/`CacheDir` и Keystore —
  граница приложения; root/OS-level malware и компрометация процесса вне scope (residual).
- **Системные special access и буфер обмена/ShareSheet** — user-mediated границы: пользователь
  выдаёт/отзывает DND/full-screen доступ и сам решает, куда отправить скопированную диагностику или
  ссылку на релиз (только публичный URL).
- **Backup/D2D:** `allowBackup=false` в manifest отключает облачный backup и device-to-device
  перенос данных приложения через backup-фреймворк; проверить на конкретных OEM — device BLOCKED.

## Threats и митигации

| Угроза | Митигация | Тест |
|---|---|---|
| MITM при обмене ключами | подписи Child/Parent + ECDH; verification code подтверждает совпадение транскрипта | happy path, tamper signature |
| Replay pairing-ответа | token 256-bit, single-use state, expiry 5 мин | replay/expiry tests |
| Перебор/подмена QR | версия протокола, подпись Child, fingerprint из QR | malformed/invalid signature/version |
| Утечка QR в лог/скриншот | QR не логируется; token одноразовый и короткоживущий | secret-scan tests |
| Кража/потеря устройства | ForgetPairedDevice удаляет trusted; повторный pairing обязателен | store removal test |
| Downgrade | strict protocol version, unsupported_version | version test |
| Несовпадение кода (атака/ошибка) | код 6 цифр; оба пользователя подтверждают; несовпадение/отказ → no trust | user_rejected/code mismatch |
| Компрометация процесса | out of scope для 004 (007/008 hardening, Keystore key non-exportable) | — |
| Keystore failure | typed error, no plaintext key fallback | adapter tests/architecture |

## Failure modes

- Invalid QR / unsupported version / expired / reused token → typed error, no session state change,
  secrets не логируются.
- Invalid signature / identity mismatch → reject, no trust saved.
- Code mismatch / user reject → no trust saved, invite invalidated.
- Trusted store failure → error, pairing не считается завершённым.
- Signaling в 005 обязан аутентифицироваться по paired identity; cleartext запрещён.

## Residual risks (BLOCKED)

- Потеря Keystore identity (reinstall/clear data, OEM keystore failure) → повторное сопряжение;
  auto-recreate не выполняется.
- Trusted store не восстанавливается через backup (llowBackup=false); integrity/rollback binding — 005.
- Ротация/миграция identity alias — 007/008.

- End-to-end pairing на двух реальных Huawei — PASS 2026-11-08 (paste-fallback, code совпал,
  trusted store); не проверены screen capture/OS-level malware, camera↔camera и Keystore OEM
  variations — 007.

## 006 phase 2: офлайн-обмен QR через экраны

Сетевой signaling реализован в 005 phase 2 (v0.3.1, ADR-0007 Accepted), но первичное сопряжение по
004-протоколу сознательно остаётся out-of-band (продукт-решение: меньше поверхности атаки до доверия): Child показывает QR приглашения, Parent сканирует его и показывает QR
ответа, Child сканирует ответ. Оба устройства независимо выводят verification code, пользователи
сравнивают и подтверждают.

### Активы и границы

- QR приглашения содержит одноразовый token (секрет), TTL 5 минут. QR ответа — только публичные
  данные (identity Parent, эфемерный ECDH-ключ, подпись).
- Камера — локальный датчик; кадры обрабатываются только в памяти и не сохраняются.
- Paste-fallback (вставка текста QR) — диагностический путь для устройств без камеры/эмулятора;
  доверие всё равно требует verification code и подтверждения.

### Угрозы и митигации (phase 2)

| Угроза | Митигация | Тест |
|---|---|---|
| Подмена QR-ответа (MITM/скриншот) | подпись Parent, привязка response transcript к hash приглашения; чужой/повторный ответ отклоняется | unit: подмена подписи, ответ другого Parent |
| Replay приглашения/ответа | token one-time + TTL 5 мин; Child-сессия допускает один ответ; повторный QR не даёт нового доверия | unit: повторное использование, expiry |
| Подбор verification code | code выводится из ECDH shared secret + транскрипта, не из QR; сравнение пользователями обязательно | unit: code mismatch/user reject |
| Секреты в логах/UI | QR payload не логируется и не показывается текстом; paste-поле маскируется и очищается; code не логируется | architecture: secret-in-log test; review strings |
| Камера/кадры | кадры не пишутся на диск, не отправляются, не логируются; сканер останавливается после распознавания/OnPause/Dispose | emulator smoke; device matrix BLOCKED |
| Скриншот QR invitation | token одноразовый и короткоживущий; подтверждение требует физического доступа к обоим устройствам | residual risk (BLOCKED: device) |
| Забытое устройство | trusted store: просмотр и forget; после forget повторное подключение требует нового pairing | unit/integration trusted store |
| Подмена trusted store (локальный malware) | out of scope 006; integrity/rollback binding — 005/008 | residual |

### Failure modes

- Камера недоступна/отказ разрешения → typed error + paste-fallback, без падения.
- Отсканирован не тот QR (ответ вместо приглашения и наоборот) → invalid_qr, состояние не меняется.
- Истёкший/повторный QR → expired/token_reused, доверие не сохраняется.
- Несовпадение/отказ code → user_rejected/code_mismatch, no trust.
- Ошибка trusted store → pairing не считается завершённым; retry возможен.
- Сеть при сопряжении не используется — LAN MITM к pairing не применим; signaling для runtime-
  сессии по-прежнему обязан быть аутентифицирован (005, ADR-0007).

### Residual risks (offline QR flow, 006 phase 2)

- **Одностороннее доверие**: офлайн QR-обмен не даёт канала, по которому Child узнаёт, что Parent
  подтвердил код, и наоборот. Каждая сторона сохраняет PairedDevice локально после собственного
  подтверждения; возможен случай, когда доверие сохранено только на одной стороне (Parent подтвердил
  раньше, чем Child отсканировал ответ, или Child подтвердил при отказе Parent). Для runtime-сессий
  (005) обе стороны обязаны проверить доверие peer при signaling; взаимность подтверждения —
  требование signaling-этапа, а не offline QR. До реализации 005 runtime-подключения BLOCKED.
- **Скриншот QR приглашения** — token одноразовый и короткоживущий (<= 5 минут), ответный QR содержит
  только публичные данные; компрометация экрана/OS-level malware — вне scope 006 (007/008).
- **Camera preview/orientation на OEM** — preview может быть повёрнут/растянут без sensor-orientation
  transform; QR-декодирование от этого не зависит (кадры идут из ImageReader), но UX требует проверки
  на реальных устройствах: **BLOCKED** (007).

### Residual risks (BLOCKED)

- Реальный QR-обмен камера↔камера не выполнялся (NOT RUN; использован paste-fallback PASS 2026-11-08);
  различные OEM/камеры, яркость/размер экрана и TalkBack — 007.
- Скриншоты/OS-level malware и компрометация процесса — вне scope 006 (007/008 hardening).

## 005 phase 2: signaling и media (ADR-0007 Accepted, вариант A)

Сетевой signaling и передача звука включаются после первичного сопряжения. Локальная LAN
недоверенная; доверие к peer определяется только сохранённой identity из trusted store (004/006),
а не IP/mDNS-именем.

### Схема (кратко)

- Child публикует NSD-сервис и слушает TCP-порт signaling; Parent находит сервис через NSD и
  подключается.
- Signaling — TLS 1.2+ с mutual authentication; сертификат peer принимается только при совпадении
  SHA-256(SubjectPublicKeyInfo) с fingerprint доверенного устройства (pinning); глобальное
  отключение TLS validation запрещено. Fallback, если Keystore-key нельзя использовать в TLS:
  эфемерный TLS-сертификат + ECDSA identity assertion, подписанный Keystore identity, с тем же
  pinning; ослабление аутентификации не допускается.
- Media — WebRTC audio-only (SIPSorcery), Opus, DTLS-SRTP; ICE — только host candidates в LAN.
- Медиа и аудиобуферы не записываются, не логируются и не отправляются никуда, кроме peer.

### Угрозы и митигации (signaling/media)

| Угроза | Митигация | Тест |
|---|---|---|
| MITM/подмена peer при подключении | TLS + pinning identity из trusted store; недоверенный peer отклоняется до SDP | contract tests: неверный fingerprint, чужой сертификат |
| Replay/повтор соединения | TLS session bind + nonce/session id; одноразовый handshake; повторный не даёт нового доверия | replay tests |
| Downgrade протокола | строгая версия signaling/media; unsupported_version → typed error, соединение не устанавливается | version tests |
| Cleartext signaling | запрещён; только TLS; architecture test на отсутствие cleartext-сокетов/HTTP | grep/arch test, review |
| Отключение TLS validation | запрещено; pinning-проверка явная, без DangerousAcceptAnyServerCertificateValidator | architecture/security test |
| Перехват/запись media | DTLS-SRTP (шифрование), без custom crypto; аудио не пишется на диск и не логируется | review + architecture test (нет File/Socket кроме adapter), no-audio-log test |
| DoS/flood в LAN | ограниченные очереди/буферы, таймауты handshake, drop-oldest для audio, лимиты размера signaling | unit tests bounds/timeout |
| Потеря control-канала | heartbeat независимо от media; ParentLossAlarm локально; reconnect policy | unit tests (005 phase 1) + integration |
| Media path без звука | media health (packets/duration) отдельно от transport connected; typed degraded/stalled | health tests + device test владельцем |
| AP isolation/guest Wi-Fi | typed error без утечки секретов; device-проверка 007 | device BLOCKED |
| Компрометация trusted store | вне scope 005; integrity/rollback — 008 | residual |
| Утечка SDP/приватных IP в production logs | логирование только counters/типов; SDP не логируется | secret-log architecture test |

### Failure modes

- TLS/pinning failure → соединение отклонено, typed error (unauthorized_peer/tls_failure), trust не
  меняется; секреты не логируются.
- Signaling timeout/peer недоступен → typed error, reconnect по policy.
- DTLS/media не поднялись → control может быть Connected, media = Stalled; UI показывает
  «нет звука», ParentLossAlarm срабатывает по локальному таймауту.
- Ручной Stop → reconnect loop отменяется, ресурсы (TLS, WebRTC, audio) освобождаются.
- Потеря сети/смена IP → network callback отменяет старые попытки; discovery/resolve заново.

### Residual risks (005 phase 2)

- **Слышимость подтверждена владельцем 2026-11-08** на Huawei nova Y90 + nova 13 Pro (Android 12,
  v0.3.1): pairing, MediaFlowing, звук, reconnect Wi-Fi, screen-off, Stop. Задержка/echo оценены
  субъективно (без жалоб); полная OEM-матрица, звонки/audio focus, BT/route, 8h soak, 100 циклов,
  battery drain — 007 (docs/operations/device-test-results-2026-11-08.md).
- ICE host-only: сети с client isolation/разными VLAN не поддерживаются (typed error; 007).
- Jitter buffer/Opus параметры — стартовые измеряемые настройки, не финальные; пересмотр по device
  метрикам.
- LAN availability: rogue mDNS/TCP connect+close может временно помешать старту; bounded retry/
  rate-limit handshake — 007 (H3/H5), trust/pinning не обходится.
- Control heartbeat (v0.4.0): ping/pong идёт по уже аутентифицированному TLS control-каналу; потеря
  pong > 15 s (единый порог из транспортных options) → typed heartbeat_missed/Degraded/Reconnecting;
  ParentLossAlarm (15 s) поднимает локальную тревогу при потере heartbeat ИЛИ media flow. v0.3.x
  уже отвечает pong (protocol v1 не менялся) — mixed-version heartbeat совместим; для собственного
  alarm/health старая сторона должна обновиться. Rate-limit/backoff и тюнинг порогов — 007.
- Trusted store — private SharedPreferences без tamper-evidence; компрометация файла потребует
  pairing/UI решения (008/007).
- Android SslStream + ephemeral mutual TLS проверены на 2 Huawei/Android 12; 13+/14+ и OEM
  security-политики — 007.
- Если SIPSorcery не пройдёт расширенную device matrix — замена адаптера на libwebrtc (ADR-0005),
  Domain/Application не меняются.

## v0.7.8: обновления, локальный ИИ плача, signaling v2, special access, диагностика, backup/D2D

### Автообновление и установка APK (ADR-0012)

Источник — публичные GitHub Releases (`update-manifest.json` в latest release, APK — соседний
asset). Клиент проверяет `schemaVersion`, `packageId`, строго больший `versionCode`, `sizeBytes`
(≤ 200 MB), SHA-256, совпадение SHA-256 сертификата подписи APK с установленным приложением,
и устанавливает только через `PackageInstaller` с системным подтверждением пользователя. Silent/
фоновых установок нет; GitHub token/секреты в APK не встраиваются; `REQUEST_INSTALL_PACKAGES`
используется только для системного диалога.

| Угроза | Митигация | Тест/проверка |
|---|---|---|
| Подмена manifest/APK при компрометации GitHub-аккаунта/репозитория | trust anchor — подпись APK: сертификат нового APK обязан совпасть с установленным; чужой APK установить нельзя; manifest не может изменить подпись | unit/contract tests обновления (`UpdatesAuditGuardTests`, validator/downloader tests); release workflow пинит сертификат APK (`vars.RELEASE_SIGNING_CERT_SHA256`) |
| MITM/redirect на чужой хост | HTTPS system trust, проверка финального URI после redirect: https + точный allowlist хостов | update downloader/security tests |
| Downgrade/подмена версии | `versionCode` строго больше установленного; проверка packageId/schema | validator tests |
| Disk exhaustion / огромный ответ | лимиты размера manifest (64 KiB), APK (200 MB), потоковая загрузка, очистка temp | update tests/limits |
| Silent/фоновая установка | только `PackageInstaller` + пользовательское подтверждение; `UnknownSourcesRequired` обрабатывается явно | Android installer tests/review; device-проверка unknown-sources — BLOCKED |
| Подмена `versionName`/`notes` в manifest | manifest не подписан: compromised manifest может показать ложную versionName/заметки, но не установить чужой APK; `sizeBytes`/`versionCode` ограничены | accepted risk (ADR-0012); future work — подпись manifest |
| Компрометация signing key | ротация keystore — owner-gated 008; смена ключа несовместима с обновлением «поверх»; подпись APK pinning остаётся | runbook/owner process; residual |

Failure modes: нет сети/ошибка HTTP → typed error, повтор позже; несовпадение SHA-256/размера/
сертификата → установка отклонена, файл удаляется/не используется; неизвестный `versionCode`/
`packageId`/схема → отказ без установки; отключённая автопроверка → ручная кнопка работает.

Residual/accepted: manifest не подписан (компрометация GitHub может дать DoS/ложные notes, но не
установку чужого APK); компрометация signing key — решение владельца; GitHub видит IP/User-Agent
при запросе (отражено в privacy policy/data safety); device-проверка установки на OEM — BLOCKED.

### Локальный ИИ плача (YAMNet INT8, ONNX Runtime)

Модель и метки вшиты в APK (`Assets/cry_yamnet_int8.onnx`, `cry_labels.txt`), загружаются только из
`AssetManager`, без HTTP/сокетов; PCM обрабатывается в памяти, не пишется на диск, не логируется и
не отправляется по сети; ошибки инференса — typed-коды без аудиоданных. Child использует детектор
для гейта передачи (`CryTransmitGate`), Parent — для подтверждения плача/тревоги; при недоступности
модели — DSP-fallback.

| Угроза | Митигация | Тест/проверка |
|---|---|---|
| Подмена/повреждение модели в APK | SHA-256/размеры файлов закреплены в `CryModelAssets`; APK подписан release keystore | `CryModelAssetTests` (хэши, отсутствие сетевых загрузок) |
| Утечка аудио через ИИ/логи/сеть | инференс только локально в RAM; лог — только тип ошибки; телеметрия без аудио | `CryModelAssetTests`, privacy/log architecture tests, review |
| Ложные срабатывания/пропуски плача | консервативные пороги, подтверждение 2 окнами, DSP-fallback; явный тумблер ИИ | particle/unit tests; качество на отложенном наборе НЕ подтверждено (accepted risk) |
| CPU/батарея/размер APK | инференс раз в 200 мс в отдельном потоке (`IntraOpNumThreads=1`), модель ~5 МБ + нативные libs | device-замеры — BLOCKED (владелец) |

Residual: модель не медицинское изделие, порог качества не подтверждён на размеченном наборе
(`docs/product/cry-model-card.md`); device-замеры CPU/батареи и инференса на реальном плаче — BLOCKED.

### Signaling v2 и доставка настроек Parent → Child

`CurrentVersion = 2`; новые кадры `Settings=9`, `SettingsAck=10`, `CryState=11`, `CryStateAck=12`
(строгая валидация payload), настройки чувствительности/автокалибровки/ИИ и состояние плача
передаются по уже аутентифицированному TLS-каналу с pinning identity из trusted store. Старые APK
отклоняются на handshake (`UnsupportedVersion`). Секретов/аудио в кадрах настроек нет; повторы
ограничены интервалом/таймаутами.

| Угроза | Митигация | Тест/проверка |
|---|---|---|
| Подмена/инъекция настроек в LAN | TLS mutual auth + pinning identity из trusted store; строгая валидация кадров v2 | signaling contract/unit tests; architecture guards |
| Mixed-version/downgrade | strict `CurrentVersion=2`; старый peer → `UnsupportedVersion`, соединение не устанавливается | version/handshake tests |
| DoS повторами Settings/CryState | ограниченные очереди/буферы, интервалы повторов, таймауты handshake | bounds/timeout tests |
| Утечка настроек в логи | логируются только типы/коды, не значения; tuning-поля не секреты | privacy/log architecture tests |

Failure modes: `SettingsAck` не пришёл → Parent повторяет `Settings`, соединение не рвётся;
ошибка отправки `SettingsAck` на Child не завершает сессию; несовместимая версия → typed
`UnsupportedVersion` без сохранения доверия.

### DND / full-screen special access

`ACCESS_NOTIFICATION_POLICY` позволяет только каналу тревоги Parent получить `SetBypassDnd(true)`;
`USE_FULL_SCREEN_INTENT` — full-screen intent на заблокированном экране. Оба доступа выдаёт и может
отозвать пользователь в системных настройках (Android 14+ может отозвать full-screen intent).
Приложение деградирует без отказа: обычное high-importance уведомление/вибрация.

| Угроза | Митигация | Тест/проверка |
|---|---|---|
| Скрытое включение DND/full-screen без пользователя | доступы запрашиваются через системные настройки; канал alarm создаётся только для Parent-сессии; `SetBypassDnd` вызывается только при наличии доступа | `ForegroundNotificationAuditTests`, device-проверка `dumpsys`/UI — PARTIAL/NOT RUN (документ 2026-12-17) |
| Отзыв доступа/деградация тревоги | проверка доступа, fallback на high-importance уведомление + вибрация; UI/диагностика отражают состояние | unit tests + device BLOCKED |
| Навязчивый full-screen/утечка контента | тревога содержит только роль/состояние, без аудио/PII/секретов | string/notification architecture tests; review |

Residual: часть OEM (например, Huawei) выдаёт special access по умолчанию, AOSP — нет; реальный
обход DND/full-screen на двух устройствах — NOT RUN (нужен второй телефон); policy-риск магазина
отражён в `docs/store/data-safety-ru.md`.

### Диагностика и экспорт

Отчёт строится `DiagnosticsReportBuilder` и копируется в буфер обмена только по нажатию
пользователя; в него намеренно не входят fingerprint peer, IP, sessionId, аудиоданные и секреты;
включаются роль, версия, состояние foreground/media, число доверенных устройств, код/сообщение
ошибки, health, телеметрия (счётчики/uptime) и подтверждённые настройки Child.

| Угроза | Митигация | Тест/проверка |
|---|---|---|
| Утечка секретов/PII/аудио в отчёт | `DiagnosticsReportBuilder` не принимает/не выводит fingerprint/IP/sessionId/аудио/секреты; фиксированный набор полей | unit-тесты `DiagnosticsReportBuilder` + review |
| Отчёт уходит третьим лицам без ведома пользователя | копирование только по явному действию (кнопка); автоматической отправки нет; ShareSheet используется только для публичной ссылки на релиз | UI/review; strings/architecture guards |
| Буфер обмена доступен другим приложениям/пользователю | отчёт не содержит секретов/аудио/PII; пользователь сам выбирает канал передачи | accepted risk (буфер обмена ОС) |

Residual: пользователь может вставить отчёт в публичный Issue; отчёт не содержит секретов/аудио/
IP/fingerprint, но содержит версию/роль/коды ошибок; скриншоты диагностики — на усмотрение
пользователя.

### Backup / D2D / локальное хранилище

- `android:allowBackup="false"` в manifest: облачный backup и device-to-device перенос данных
  приложения через backup-фреймворк отключены; trusted store, настройки, статус обновления и
  Keystore-ключи не выгружаются.
- Trusted store/настройки — приватные `SharedPreferences` без tamper-evidence; Keystore-ключи
  non-exportable. Локальный malware/root и компрометация процесса — вне scope (residual 007/008).
- При удалении приложения/очистке данных локальные данные, trusted store и Keystore identity
  теряются → требуется повторное сопряжение; auto-recreate не выполняется (residual).

Residual/accepted (сводно):
1. Публичный репозиторий (решение владельца): код/ADR/URL публичны; секреты и keystore в Git не
   хранятся, GitHub token в APK не встраивается.
2. `update-manifest.json` не подписан (ADR-0012): возможен DoS/ложные notes при компрометации
   GitHub, но подпись APK — trust anchor.
3. Смена/компрометация release keystore — owner-gated; смена подписи ломает обновление «поверх».
4. Качество локального ИИ плача не подтверждено на отложенном наборе; не медицинское изделие.
5. Special access DND/full-screen может быть не выдан/отозван; OEM-поведение различается;
   device-проверка на двух устройствах — BLOCKED.
6. Trusted store/настройки без tamper-evidence; root/OS-level malware вне scope.
7. Backup/D2D отключены `allowBackup=false`; фактическое поведение на OEM — device BLOCKED.
8. Диагностический отчёт/буфер обмена — user-mediated канал; автоматической отправки нет.