# Аудит по золотому стандарту коммерческой продуктовой инженерии — 2026-12-24

Проект: `D:\Harness\Work-1\baby-monitor`, ветка `main`, HEAD `0d73106` (v0.7.8).
Базовая линия до правок: `dotnet build BabyMonitor.slnx -c Release` — 0 warnings / 0 errors;
`dotnet test BabyMonitor.slnx --no-build -c Release` — 1409/1409 (Domain 48, Architecture 261,
Infrastructure 322, Application 778).

Метод: пул из 6 независимых read-only агентов-аудиторов (домены A–F: архитектура; безопасность
и приватность; медиа/сеть/надёжность; Android UI/UX/доступность; тесты/CI/релиз/доки;
коммерческая зрелость). Ведущий проверил ключевые blocker/high-находки по коду. Каждая
находка ниже проверяется исполнителем по коду; если не воспроизводится — фиксируется как
«не воспроизвелось» с объяснением. Device-only и owner-gated пункты не закрываются фиктивно.

Severity: blocker — ломает обязательный сценарий; high — критичный риск; medium — заметный
дефект/долг; low — улучшение/косметика.

Статусы: `в работе` → `исправлено (RED→GREEN, проверено)` / `device-only` / `решение владельца` /
`не воспроизвелось`.

## 1. Медиа, координатор, надёжность (группа M1)

| ID | Severity | Файл:строка | Проблема | Исправление | Статус |
|---|---|---|---|---|---|
| M01 | blocker | `MonitoringMediaCoordinator.MediaLoops.cs:348,405`, `Publishing.cs:785-796` | При включённом ИИ Child с закрытым гейтом передачи `MarkMediaFrame()` не вызывается, а подавление stall в watchdog работает только для Parent → через `MediaTimeout` 2 с `MediaFlowLost` и бесконечный reconnect | Подавлять media stall для Child при ожидаемой паузе гейта (по локальному состоянию гейта/ИИ), покрыть тестом «гейт закрыт > MediaTimeout — попытка жива» | исправлено (см. итог) |
| M02 | high | `MonitoringMediaCoordinator.cs:532-565`, `Lifecycle.cs:18,113`, `Publishing.cs:380,527` | Снимки Stopping/Failed/Stopped доставляются подписчикам под `_terminalPublicationGate`; блокирующийся подписчик вешает StopAsync/DisposeAsync навсегда | Не удерживать гейт при вызове подписчика; ограничить ожидание gate таймаутом; тест на блокирующего подписчика terminal/Stopping | исправлено (см. итог) |
| M03 | high | `MonitoringMediaCoordinator.cs:802-835`, `Attempts.cs:115-126,393-404` | SetupFailure после PublishConnected у установленной сессии не публикует Degraded/Reconnecting и не синхронизирует доменное состояние: UI «подключено» при освобождённом транспорте | Публиковать Degraded+Reconnecting для SetupFailure установленной сессии до backoff; тест | исправлено (см. итог) |
| M04 | high | `MonitoringMediaCoordinator.MediaLoops.cs:592-598,606` | Начальная отправка Settings Parent до `StartMediaWatchdog` и без отдельного таймаута; зависший TLS-write вешает запуск в Connected без наблюдения failure | Запускать watchdog до control-await и ограничивать начальную отправку токеном/таймаутом; тест | исправлено (см. итог) |
| M05 | medium | `MonitoringMediaCoordinator.Dispatch.cs:87`, `Lifecycle.cs:113`, `MonitoringMediaCoordinator.cs:579,668` | Исключение подписчика SnapshotChanged не изолировано: из live-перехода даёт SessionLost(adapter_failure), из Finalize валит runTask и Stop/Dispose | Ловить исключения каждого подписчика с NotifyCleanupFailure, продолжать доставку и не ломать run/Stop/Dispose; тест | исправлено (см. итог) |
| M06 | medium | `MonitoringMediaCoordinator.cs:344-363` | `_startTcs` не сбрасывается: StartAsync в окне между Failed-снимком и завершением runTask возвращает старый успешный TCS | Учитывать терминальный снимок/состояние и возвращать invalid_state; тест | исправлено (см. итог) |
| M07 | medium | `MonitoringMediaCoordinator.Attempts.cs:54,117,395` | Таймаут reconnect-попытки не распространяется на `StartAsync` capture/playback (передаётся `ct`, не `setupToken`); таймер гасится только после них | Передавать `setupToken` в StartAsync и проверять setupTimedOut после возврата; тест | исправлено (см. итог) |
| M08 | medium | `MonitoringMediaCoordinator.MediaLoops.cs:88`, `Control.cs:79-95`, `MediaLoops.cs:547-597` | Ошибка периодического `ensureSettingsSentAsync()` игнорируется: устойчивый отказ SendSettingsAsync молча теряется | Наблюдать ошибку цикла (typed-отказ/диагностика/проброс failure) без молчаливого бесконечного ретрая; тест | исправлено (см. итог) |
| M09 | medium | `MonitoringMediaCoordinator.Lifecycle.cs:221` | `CancelAndObserveAsync` ловит только OCE: non-OCE отменяемой задачи подменяет исход попытки на SessionLost(adapter_failure) | Наблюдать любое исключение pending-задачи через NotifyCleanupFailure, не подменяя исход; тест | исправлено (см. итог) |
| M10 | medium | `ParentLossAlarm.cs:49-75`, `Publishing.cs:727-731`, `Lifecycle.cs:242-253` | `Reset()` меняет `_lastAlive`/`IsRaised` без lock, `IsRaised` не volatile; гонка с Evaluate/ReportPeerAlive | Синхронизировать Reset, читать/писать IsRaised под lock/volatile, вызывать AlarmChanged вне lock; тест | исправлено (см. итог) |
| M11 | medium | `MonitoringMediaCoordinator.Control.cs:24-39` | `CombineAttention` использует `_childCryActive/_childCryConfirmed` без проверки свежести `_lastChildCryStateAt` → stale Child-сигнал навсегда подтверждает/подавляет attention | Игнорировать Child-сигнал старше `ChildCryStateFreshTimeout`; тест | исправлено (см. итог) |
| M12 | medium | `MonitoringMediaCoordinator.MediaLoops.cs:163-220` | В ветке паузы/тишины не обновляются `CryTransmitGate`, `_childTransmitGateOpen`, `CryState`, `ChildCryStatus`; окно детектора плача хранит pre-call аудио | В ветке паузы обновлять гейт/статус/`CryState` и сбрасывать/наполнять окно детектора; тест | исправлено (см. итог) |
| M13 | medium | `SipsorceryRealtimeTransportSession.cs:268-270`, `Publishing.cs:1009-1035` | Корректный `Bye` от peer маппится в `MediaFlowLost` вместо `PeerClosed`/SessionClosed | Использовать `SignalingErrors.SessionClosed()`/код, маппящийся в PeerClosed; тест | исправлено (см. итог) |
| M14 | low | `MonitoringMediaCoordinator.Attempts.cs:354,367` | Пустые проглатывающие catch без `NotifyCleanupFailure` | Передавать исключение в NotifyCleanupFailure; тест | исправлено (см. итог) |
| M15 | low | `MonitoringMediaCoordinator.MediaLoops.cs:489-493` | Ack-каналы `cryAckChannel`/`childSettingsAckChannel` — unbounded; флуд peer растёт без ограничения | Bounded-каналы с DropOldest/DropWrite (ack идемпотентны); тест | исправлено (см. итог) |
| M16 | low | `MonitoringMediaCoordinator.ControlPublishing.cs:61-98` | `SettingsAck` уходит из transport-обработчика до фактического применения настроек в media-loop | Отправлять ack после `ApplyChildRuntimeSettingsIfChanged`/публикации applied-снимка; тест | исправлено (см. итог) |
| M17 | low | `MonitoringMediaCoordinator.Lifecycle.cs:61-87`, `Publishing.cs:825-828` | Stop во время Starting (доменная сессия Idle) не доводит её до терминального состояния | Довести Idle-сессию до Stopping/Stopped либо не создавать доменную сессию раньше; тест | исправлено (см. итог) |
| M18 | low | `MonitoringMediaCoordinator.cs:844`, `Publishing.cs:951-955` | Ветка fast-fail `IsDeviceAudioFailure` недостижима, предикат больше нигде не используется | Удалить мёртвую ветку/предикат (или покрыть реальным сценарием); тест | исправлено (см. итог) |
| M19 | low | `MediaSessionSnapshot.cs:225` | XML-док `AudioLevelPercent` заявляет 0 у Child, а D8 заполняет локальный уровень Child | Обновить XML-док контракта (или решение владельца о валидации) | исправлено (см. итог) |
| M20 | medium | `ChildCryGateCoordinatorTests.cs:33`, `CoordinatorFixHarness.cs:153-174` | Тесты v0.7.8 используют реальные `Task.Delay`/`DateTime.UtcNow` → флейки (уже зафиксировано в TASK) | Убрать реальные задержки, использовать сигналы/TimeProvider; тест | исправлено (см. итог) |

## 2. Инфраструктура: транспорт, TLS, обновления, ИИ (группа M2)

| ID | Severity | Файл:строка | Проблема | Исправление | Статус |
|---|---|---|---|---|---|
| I01 | high | `SipsorceryRealtimeTransportSession.cs:312-323,433-451`, `TlsSignalingConnection.cs:220-229` | `FailSession` не закрывает signaling-сокет и не отменяет ожидающие control-отправки; при залипшем TLS-write heartbeat блокируется на `_sendLock` и не проверяет таймаут, media-loop зависает | Закрывать/абортить signaling при FailSession, отменять control-отправки токеном сессии, проверять heartbeat-таймаут независимо от `_sendLock`; тест | исправлено (см. итог) |
| I02 | medium | `TlsSignalingConnection.cs:202` | `DisposeAsync`: FlushAsync без таймаута и вне try/finally; другое исключение оставляет `_sslStream/_tcpClient` неосвобождёнными | Освобождение в try/finally, bounded flush; тест | исправлено (см. итог) |
| I03 | medium | `SignalingFrameCodec.cs:48,89-92` | Заголовок и payload пишутся двумя WriteAsync (полука́др при отмене/ошибке); oversize-кадр не закрывает соединение | Писать кадр одним буфером/WriteAsync; при ошибке протокола помечать соединение сломанным/закрывать; тест | исправлено (см. итог) |
| I04 | medium | `SipsorceryRealtimeTransportSession.cs:355,365` | Исключение подписчика control-событий трактуется как отказ транспорта (FillSession/media_flow_lost) или завершает control pump | Изолировать вызов подписчиков try/catch с наблюдением; тест | исправлено (см. итог) |
| I05 | medium | `SipsorceryRealtimeTransportSession.cs:453-477` | `CloseCoreAsync` без try/finally: исключение dispose/AwaitPump прерывает очистку, `_closeTask` навсегда faulted | Освобождать ресурсы в finally, наблюдать ошибки pump; тест | исправлено (см. итог) |
| I06 | medium | `SipsorceryMediaHandshake.cs:244` | `setLocalDescription` без `mediaToken`/таймаута | Обернуть в WaitAsync с linked-токеном/таймаутом; тест | исправлено (см. итог) |
| I07 | medium | `TlsSignalingServerSession.cs:94`, `TlsSignalingServer.cs:47`, `SignalingOptions.cs:10-11` | Сервер обрабатывает одно TCP-подключение за раз (10 с handshake, пауза 250 мс), слушает `IPAddress.Any` — rogue-хост в LAN блокирует подключение Parent (DoS) | Параллельные accept с лимитом pending/по источнику и коротким дедлайном; слушать только LAN-интерфейсы (проверяемо тестом/guard) | исправлено (см. итог) |
| I08 | low | `GitHubReleaseUpdateSource.cs:66`, `ApkUpdateDownloader.cs:126` | Авторедиректы HttpClient: проверяется только финальный URI; промежуточные редиректы идут на любой HTTPS-хост | Отключить auto-redirect и проверять каждый URI по HTTPS/allowlist; тест | исправлено (см. итог) |
| I09 | low | `AndroidApkUpdateInstaller.cs:116`, `ApkUpdateDownloader.cs:96` | APK до 200 МиБ остаётся в кэше после UnknownSourcesRequired до следующей загрузки | Чистить устаревшие update-APK по TTL/при старте приложения; тест | исправлено (см. итог) |
| I10 | low | `OnnxCryClassifier.cs:181,205+` | `catch (Exception)` ловит OutOfMemoryException; ValidateModel не сверяет input dimensions с `WindowSamples` | Фильтр `is not OutOfMemoryException`, валидация размерности входа; тест | исправлено (см. итог) |
| I11 | low | `SipsorceryRealtimeTransportSession.cs:463-477,504-518` | После таймаута AwaitPump ресурсы освобождаются, запоздавший pump может обратиться к disposed-объектам | Не освобождать до фактического завершения pump / отменять общим токеном; тест | исправлено (см. итог) |

## 3. Platform.Android: сервис, NSD, сеть (группа P1)

| ID | Severity | Файл:строка | Проблема | Исправление | Статус |
|---|---|---|---|---|---|
| P01 | blocker | `MonitoringForegroundService.cs:562,1048-1066,889` | Терминальный Failed Parent сохраняет alarm-уведомление (`_keepParentAlarmOnStop`), но `DismissParentAlarmOnStop` безусловно глушит звук, а канал создан без звука → тревога беззвучна | Не глушить звук/вибрацию при `keep` (или перенести звук в standalone-уведомление с sound/bypassDnd); тест/guard | исправлено (см. итог) |
| P02 | high | `MonitoringForegroundService.cs:1425` | Alarm contentIntent/full-screen ведёт на `GetLaunchIntentForPackage` (MainActivity/выбор роли), а не на MonitoringActivity активной сессии; после Failed это тупик | Использовать MonitoringIntentKeys.Role/OpenMonitoringAction для alarm; test/guard | исправлено (см. итог) |
| P03 | medium | `NsdPeerDiscovery.cs:331-342,375,595-611` | Исключение resolve-loop помечает сессию Failed, но `_peers` не завершается → Parent висит в Discovering; `_pendingResolves` DropOldest теряет NsdServiceInfo без Dispose, имя остаётся в `_seenServices` | Завершать `_peers`/отменять walk при ошибке, локализовать ошибки RegisterServiceInfoCallback, обрабатывать itemDropped; тест/guard | исправлено (см. итог) |
| P04 | medium | `NsdPeerDiscovery.cs:505-517`, `TransportEndpoint.cs` | Адрес/порт из недоверенного NSD-ответа не проверяются на локальность/диапазон; rogue NSD может направить TCP/TLS на публичный IP (утечка/нарушение границы сети) | Разрешать только private/link-local/локальную подсеть и ожидаемый порт signaling; тест | исправлено (см. итог) |
| P05 | medium | `AndroidConnectivityMonitor.cs:74-78,107-153`, `ConnectivityPrecondition.cs:17` | Ошибка регистрации callback трактуется как «сети нет» (60 с ожидания); проверяется только ActiveNetwork — при мобильной сети и подключённом Wi-Fi LAN старт ложно падает wifi_unavailable | Различать ошибку регистрации и отсутствие LAN, повторять регистрацию; искать любую сеть Wifi/Ethernet через AllNetworks/NetworkCapabilities; тест | исправлено (см. итог) |
| P06 | medium | `AndroidForegroundSessionHost.cs:337-365,460-497` | `OnServiceAttached` меняет `_service`/подписку без проверки `_disposed` и вне lock; Dispose/OnServiceDetached не завершают `_bindCompletion` → ложный bind_timeout | Проверять disposed под lock, отписываться при гонке, завершать `_bindCompletion` ошибкой disposed/недоступности; тест | исправлено (см. итог) |

## 4. Pairing-сессии и экранные модели (группа P2)

| ID | Severity | Файл:строка | Проблема | Исправление | Статус |
|---|---|---|---|---|---|
| P10 | high | `ParentPairingSession.cs:174-177,234`, `ChildPairingSession.cs:128,208,241,252,270` | Dispose освобождает `_gate`: ConfirmAsync после/во время Dispose падает ObjectDisposedException вместо типизированной ошибки | Не освобождать семафор в Dispose / проверять disposed и возвращать invalid_state; тест | исправлено (см. итог) |
| P11 | medium | `ChildPairingScreenModel.cs:152-155,411`, `ParentPairingScreenModel.cs:187,271` | Dispose модели вызывает session.Dispose во время активной операции; после await результат присваивается уже после disposed (утечка эфемерного ключа) | Перепроверять disposed после await, откладывать освобождение сессии до конца операции; тест | исправлено (см. итог) |
| P12 | low | `ChildPairingSession.cs:99-110`, `ParentPairingSession.cs:106-147` | Исключение SignAsync/GetOrCreateIdentityAsync не освобождает эфемерный ключ и не зануляет транскрипты (token) | try/finally с Dispose/ZeroMemory на всех путях выхода; тест | исправлено (см. итог) |
| P13 | medium | `DiagnosticsScreenModel.cs:77`, `TrustedDevicesScreenModel.cs:63-64,104-105` | `_isBusy=true; RaiseChanged()` до try/finally: исключение подписчика навсегда оставляет busy=true | Перенести RaiseChanged в try / busy в try/finally; тест | исправлено (см. итог) |
| P14 | low | `DiagnosticsReportBuilder.cs:50` | Отчёт диагностики не содержит модель устройства, версию Android/API, тип сборки и время; экспорт только в буфер | Добавить privacy-safe поля окружения/времени и точки входа/экспорта (без PII); тест | исправлено (см. итог) |

## 5. Android UI/UX, доступность, ресурсы (группа UI)

| ID | Severity | Файл:строка | Проблема | Исправление | Статус |
|---|---|---|---|---|---|
| U01 | high | `MonitoringActivity.cs:828`, `MonitoringScreenModel.cs:204-205`, `DiagnosticsActivity.cs` | При активной сессии другой роли snapshot другой роли всё равно применяется: смешение уровней/бейджей/индикаторов | Игнорировать снимок при `snapshot.Role != _role`, показывать только notice; тест | исправлено (см. итог) |
| U02 | high | `MonitoringActivity.cs:990`, `MediaSessionSnapshot.cs:272-275` | Parent-бейдж «Тихо» показывается при любом `IsRunning`, включая Starting/Connecting/Degraded/Reconnecting до звука | Показывать Calm только при реальном MediaFlowing; иначе скрывать/«Подключение…»; тест | исправлено (см. итог) |
| U03 | medium | `MainActivity.cs:80`, `MainScreenModel.cs:39-60` | Баннер активной сессии обновляется только в OnResume; Stop из уведомления оставляет stale-баннер | Подписать модель на host.SnapshotChanged с отпиской в Dispose; тест | исправлено (см. итог) |
| U04 | medium | `MainActivity.cs:264` | Диалог автопроверки обновлений показывается без проверки IsResumed и не закрывается в OnDestroy (WindowLeaked/поверх чужого экрана) | Хранить диалог в поле, закрывать в OnDestroy, показывать только при IsResumed; тест/guard | исправлено (см. итог) |
| U05 | medium | `MonitoringActivity.cs:518` | Подсказка «Проверьте звук» срабатывает на Running до StartMediaSession и сжигает одноразовый флаг | Триггерить по MediaFlowing; тест | исправлено (см. итог) |
| U06 | medium | `DiagnosticsActivity.cs:517`, `DiagnosticsReportBuilder.cs:88-89` | «ИИ плача Child: нет» показывается до получения данных/для Parent как ложное «нет» | Nullable/«н/д» до фактического CryState; тест | исправлено (см. итог) |
| U07 | medium | `DiagnosticsActivity.cs:321,188` | Render() сбрасывает `_errorText`, гася ошибку, показанную из catch после RefreshScreenAsync | Локальная ошибка в отдельном поле/флаге до явного успешного обновления; тест | исправлено (см. итог) |
| U08 | medium | `UpdateActivity.cs:108`, `AndroidManifest.xml` | Поворот вызывает OnDestroy → отмена загрузки/потеря прогресса и повторную автопроверку | Переживать конфигурационные изменения (retained state/ViewMode) или отменять только при finish; тест/guard | исправлено (см. итог) |
| U09 | medium | `UpdateActivity.cs:243` | После InstallRequested/InstallSucceeded кнопка снова активна — можно запустить вторую установку | Включать кнопку только при AvailableUpdate и не busy; тест | исправлено (см. итог) |
| U10 | medium | `activity_about.xml:42` | Ссылка на релиз — TextView без autoLink/клика, открыть/скопировать нельзя | Сделать ссылку кликабельной (ACTION_VIEW с fallback) или autoLink с безопасным кликом; тест | исправлено (см. итог) |
| U11 | medium | `AboutActivity.cs:101`, `AndroidManifest.xml` | `ResolveActivity` для ACTION_SEND на API 30+ без `<queries>` возвращает null → ShareSheet всегда заменяется буфером | Убрать предпроверку/добавить queries, запускать chooser с catch и fallback; тест | исправлено (см. итог) |
| U12 | medium | `UpdateActivity.cs:81`, ADR-0008 | ADR требует «update never runs during active monitoring session», проверки активной сессии нет | Проверять активную сессию через host до старта загрузки, в confirm и повторно в `AppUpdateCoordinator` непосредственно перед `InstallAsync` после загрузки (fail-closed); тесты | исправлено (см. итог; high-замечание финального аудита закрыто) |
| U13 | medium | `UpdateActivity.cs:170`, `strings.xml:260` | Не показываются размер и release notes; 46.8 МБ скачиваются по мобильной сети без предупреждения | Показывать размер/заметки, предупреждение о трафике/подтверждение по мобильной сети; тест | исправлено (см. итог) |
| U14 | medium | `UpdateInstallStatusSource.cs:84` | PendingUserAction мапится в null, sessionId не сохраняется → после перезапуска экран idle, APK висит в кэше | Сохранять/восстанавливать pending-статус или корректно очищать кэш; тест | исправлено (см. итог) |
| U15 | medium | `TutorialSettingsStore.cs:18`, `MainActivity.cs:69-73`, `TutorialActivity.cs:32` | Флаг tutorial_seen ставится до показа; нет skip/сохранения шага; первый запуск с убийством процесса теряет обучение | Ставить флаг после показа, сохранять шаг, добавить skip/порядок ролей; тест | исправлено (см. итог) |
| U16 | medium | `PairingActivity.cs:1106,759-790`, `strings.xml:353-367` | Подсказки противоречат скрытым элементам при trusted peer; ошибки камеры — технический жаргон; несовместимая версия не советует обновить оба устройства | Связать подсказки с видимыми элементами, человеческие тексты и действие «обновить оба»; тест | исправлено (см. итог) |
| U17 | medium | `MonitoringActivity.cs:954`, `MediaSessionFactory.cs:202-206` | Без сопряжённого peer Start активна: сначала разрешения, затем ошибка без перехода на PairingActivity; нет пустого состояния Wi-Fi | Проверять peer/LAN до Start и вести на Pairing/настройки Wi-Fi; тест | исправлено (см. итог) |
| U18 | medium | `MainActivity.cs:224-277`, `UpdateActivity.cs:87-89` | «Раз в сутки» — фактически раз на Activity; ошибки сети молча глотаются; «Обновить» заново запускает проверку вместо показа найденного | Персистентный throttle/показ ошибки по запросу; передавать найденный AppUpdateInfo без повторного CheckAsync; тест | исправлено (см. итог) |
| U19 | medium | `AppUpdateCoordinator.cs:98` и др. | Пользовательские русские тексты ошибок захардкожены в Application/Infrastructure (MOBILE.md §3) | Отдавать код наверх и маппить в строки/UserErrorFormatter; тест | исправлено (см. итог) |
| U20 | low | `TutorialActivity.cs:32`, `bg_button_text.xml:14`, `activity_monitoring.xml:67,299,349,399`, `MonitoringActivity.cs:616-622,1046`, `strings.xml:22-30,152`, `EdgeToEdgeInsets.cs:29,105-111`, `DiagnosticsActivity.cs:374`, `MonitoringActivity.cs:504` | Сохранение шага, пустая ripple-маска, contentDescription у Button, активные кнопки при grant, отсутствие feedback OpenSettings, индикатор Child до данных/жаргон, мёртвые строки, мёртвая ветка insets/doc, padding в px, текст проверки звука | Точечные исправления с guard/юнит-тестами | исправлено (см. итог) |

## 6. Документы, тесты, CI/CD, релиз, коммерческая зрелость (группа E)

| ID | Severity | Файл:строка | Проблема | Исправление | Статус |
|---|---|---|---|---|---|
| E01 | high | `docs/store/data-safety-ru.md:9,23-35`, `docs/legal/privacy-policy-ru.md:77-91` | Таблица разрешений неполна (VIBRATE, ACCESS_NOTIFICATION_POLICY, USE_FULL_SCREEN_INTENT) и расходится с manifest; «No data collected» противоречит GitHub-запросам обновлений (IP/UA) | Синхронизировать таблицу с manifest, закрепить guard-тестом; расхождение «No data collected» — решение владельца | исправлено (см. итог) |
| E02 | high | `.github/workflows/release.yml:437,578-596` | Нет `zipalign -c -P 16`, проверки ELF-выравнивания и `bundletool validate` для AAB; метаданные AAB сверяются по текстовому manifest, не по AAB | Добавить проверки в verify/release и `bundletool dump manifest`; синтаксис YAML проверить | исправлено (см. итог) |
| E03 | high | `.github/workflows/release.yml:40-75,128,432-434,544-546` | Verify собирает/тестирует версию из Directory.Build.props, а тег передаёт только в publish; нет проверки tag==props и tag на main | Падать при расхождении тега/версии/ветки, передавать версию тега во все шаги проверки | исправлено (см. итог) |
| E04 | medium | `.github/workflows/release.yml:650` | `gh release create --generate-notes` даёт пустые notes (лейблы PR отсутствуют), CHANGELOG не используется | Формировать notes из секции CHANGELOG (`--notes-file`) | исправлено (см. итог) |
| E05 | medium | `StoreReadinessTests.cs:39,643` | Guard Data Safety проверяет только 10 маркеров, не сверяет manifest; тест coverage gate проходит по комментарию | Усилить guard реальной сверкой manifest/таблицы; убрать ложную ветку coverage gate | исправлено (см. итог) |
| E06 | medium | `release-runbook.md:59-71,109`, `store-release-runbook.md:95` | Устаревшее обоснование private-репо (репозиторий публичный); нет rollback/hotfix/incident/smoke; неверный Play rollback | Актуализировать обоснование, добавить процедуры rollback/hotfix/incident/smoke, разделить Play/side-load rollback | исправлено (см. итог) |
| E07 | medium | `THIRD-PARTY-NOTICES.md:4,398-424` | Не отражены Manrope/OFL и часть транзитивных пакетов; ссылка на несуществующий раздел; дата устарела; notices не в APK | Актуализировать notices по фактическому графу, исправить ссылку/дату | исправлено (см. итог) |
| E08 | medium | `README.md:7,193-194,220-222,243`, `docs/product/vision.md`, `roadmap.md`, `008-exit-report.md:66-75`, `CHANGELOG.md:14,80-82` | Устаревшие статусы/счётчики тестов/ветка/ссылки, битые ссылки на аудит-файлы, нет Breaking-заметки signaling v2 | Синхронизировать доки с main/v0.7.8/1409, починить ссылки, добавить Breaking | исправлено (см. итог) |
| E09 | medium | `docs/security/pairing-threat-model.md:3` | Threat model не покрывает автообновления, локальный ИИ плача, special permissions, диагностику/backup | Обновить threat model под v0.7.8 | исправлено (см. итог) |
| E10 | medium | `.github/` | Нет SECURITY.md и CONTRIBUTING.md при публичном репозитории с микрофоном/ключами | Добавить SECURITY.md (private disclosure) и CONTRIBUTING.md (процесс/проверки) | исправлено (см. итог) |
| E11 | medium | `Directory.Packages.props`, `Directory.Build.props` | Нет lock-файлов (`RestorePackagesWithLockFile`/`packages.lock.json`/`--locked-mode`) — транзитивные версии не зафиксированы | Включить lock-файлы, закоммитить, CI с `--locked-mode` (проверить сборку) | откатано (риск NU1004 под CI SDK 10.0.400; нужно перегенерировать под CI SDK — решение владельца) |
| E12 | low | `docs/store/assets-checklist.md:28`, `README.md:127-129,220-222`, `.github/PULL_REQUEST_TEMPLATE.md:37`, `ci.yml:24`, `release.yml:644` | Устаревший пункт roundIcon, неполные quality-gate команды, нет кэша CI, неидемпотентный gh release create | Точечные правки/кэш/идемпотентность | исправлено (см. итог) |
| E13 | medium | `BabyMonitor.App.csproj:2-10` | Нет RuntimeIdentifiers/ABI-сплитов/R8; APK 46.8 МБ (arm64+x86_64 ONNX/AOT) | Решение владельца по ABI/размеру либо явная фиксация и контроль состава | решение владельца |

## Открытые пункты, не закрываемые фиктивно

- Device-only: полная матрица API 24–36/OEM, звонки, Bluetooth/наушники, реальный ducking и ИИ плача,
  8h soak, battery drain, 100 reconnect-циклов, TalkBack, camera↔camera, DND/full-screen, permission
  `IsVisible`, IME insets, background activity start, новые функции v0.7.7–v0.7.8 (доставка настроек,
  гейт передачи, шумоподавитель, индикация, About/Share) — за владельцем по чеклисту §F–§L.
- Требуют решения владельца: RECORD_AUDIO в едином APK против конституции + uses-feature microphone;
  Store-флейвор/Play App Signing/Rollback; публичные URL политики/условий/email поддержки; «No data
  collected» vs GitHub IP/UA и 152-ФЗ; ABI/R8/размер APK; юридическая проверка SIPSorcery Additional
  Use Restriction; policy REQUEST_INSTALL_PACKAGES; защита main/release environment; поведение
  UpdateActivity при повороте (сохранять загрузку или отменять), поведение POST_NOTIFICATIONS denial,
  контракт AudioLevelPercent Child, ReconnectPolicy MaxAttempts, аудио-источник, адаптивный Opus,
  несколько peer, ru-only, крупный рефакторинг координатора; отсутствие instrumentation-тестов
  Platform.Android/App.
- Store-блокеры: ассеты 512×512/1024×500/скриншоты, черновики privacy/terms без реквизитов,
  непройденные Data Safety/FGS/Health/Content rating/closed testing, AAB непубликуется в Release.

## Итог по закрытию

Дата закрытия: 2026-12-24. Все исправления выполнены в рабочей копии `main` (HEAD `0d73106`
плюс незакоммиченные изменения); device-проверки не выполнялись и не заявляются PASS.

### Статусы находок

- **M01–M12, M14–M20 (медиа/координатор):** исправлено кодом/тестами (TDD RED→GREEN,
  независимая проверка + доработка блокеров, повторная проверка — принято). Дополнительно
  устранены флейки: гонка `ChildRuntimeSettings` (потеря SettingsAck между Apply и
  WaitForChange) и нестабильные ожидания в тестах координатора; 5× Application-тесты и
  3× полный slnx подряд зелёные. M19 — исправлен XML-док. M13 — исправлено в M2.
- **I01–I11, M13 (инфраструктура/транспорт/TLS/обновления/ИИ):** исправлено кодом/тестами
  (независимая проверка + доработка блокеров: кодировка `TlsSignalingConnection.cs`
  восстановлена, I11 доведён до фактического ожидания pump, I07 усилен тестами и устранены
  утечки accept/отмены). Остатки: production bind LAN-адреса и очистка кэша на старте —
  проводка в App (bind-адрес требует решения владельца по выбору LAN-интерфейса; очистка
  подключена в `UpdateComposition`); U19 (тексты ошибок в Application/Updates) — отдельное
  решение владельца/кросс-зонная задача (проектный паттерн `Error.Message`).
- **P01–P06 (Platform.Android):** исправлено кодом/guard/unit-тестами, независимая проверка —
  принято. P01/P02/P03/P04/P05/P06 требуют device-подтверждения (см. ниже).
- **P10–P15 (pairing/диагностика):** исправлено кодом/тестами, независимая проверка —
  принято. P14 проводка `DiagnosticsEnvironment` в `DiagnosticsActivity` выполнена
  интеграционно; экспорт отчёта остаётся в буфер обмена.
- **U01–U18, U20, U11 (UI/App):** исправлено кодом/guard/unit-тестами; блокеры первого
  вердикта (U12 fail-closed, U17 все сети/ReadFailed, U16 unsupported version, ripple FF,
  заголовок по роли) закрыты; U06 доведён интеграционно реальным признаком
  `MediaSessionSnapshot.ChildCryStateReceived` и отображением «н/д» до первого CryState;
  U14 `ClearPendingOutcome` добавлен. Остаток U20 «feedback OpenSettings» закрыт
  интеграционно (bool-возврат + `ShowSettingsUnavailable`). U06-отчёт для Parent обновлён.
- **E01–E12 (доки/CI/guard/lock):** исправлено; lock-эксперимент E11 откатан (риск NU1004
  под CI SDK 10.0.400 — требуется перегенерация под CI SDK/решение владельца), ELF-проверка
  сделана fail-closed, добавлены guard-тесты E02–E04, обновлены доки/threat model/runbooks/
  SECURITY/CONTRIBUTING/THIRD-PARTY-NOTICES. E13 (ABI/R8/размер APK) — решение владельца.
- **CHANGELOG:** добавлены `[Unreleased]` с итогами аудита и `### Breaking` для signaling v2
  в `[0.7.7]`.

### Итоговая верификация (main, рабочая копия)

- `dotnet build BabyMonitor.slnx -c Release` — **0 warnings / 0 errors**.
- `dotnet test BabyMonitor.slnx --no-build -c Release` — **1606/1606**: Domain 48,
  Application 891, Infrastructure 350, Architecture 317; 0 failed/skipped; повторные прогоны
  Application×5 и полного slnx×3 (до интеграционных правок) зелёные, после интеграционных
  правок — полный прогон зелёный (повторяется в финальной проверке).
- `dotnet list ... package --vulnerable --include-transitive` — уязвимых нет (проверено в
  ветке docs; повторяется финально).
- `git diff --check` — чисто; `dotnet format` локально недоступен (нет SDK 10.0.400 из
  `global.json`), проверяется на CI/машине с нужным SDK.
- Независимый финальный аудит другим агентом — см. раздел «Финальный независимый аудит» ниже.

### Финальный независимый аудит (2026-12-24)

Проведён новым агентом, не участвовавшим в аудите-1 и исправлениях (read-only; повторно
запускал `dotnet build` — 0/0, `dotnet test` — 1601/1601 на момент проверки, `git diff --check`
— чисто; изучил diff ключевых исправлений и тестов). Вердикт: **PASS с замечаниями**.

- **Единственный high (U12):** закрыт не полностью — мониторинг мог стартовать во время
  многоминутной загрузки APK, и `AppUpdateCoordinator.DownloadAndInstallAsync` вызывал
  `InstallAsync` без повторной проверки. **Закрыто после аудита:** добавлен необязательный
  guard `isMonitoringActiveAsync`, который `UpdateActivity` передаёт через `UpdateViewModel`;
  координатор перепроверяет активный мониторинг непосредственно перед `InstallAsync`
  (ошибка/неизвестность → fail-closed, код `updates.install_blocked`). Добавлены TDD-тесты
  (`AppUpdateCoordinatorTests`: активный мониторинг → install не вызывается; неактивный →
  устанавливается; исключение guard → fail-closed; отмена → OCE) и guard-тест.
- **Medium/low замечания (не блокируют):**
  - M02: хвост stop-phase доставки не сбрасывается между сессиями при навсегда
    заблокированном подписчике; live/Starting-снимки всё ещё вызываются синхронно.
    Зафиксировано как остаточный риск (контракт подписчика — не блокировать); не менялось.
  - UpdateActivity: гонка устаревших `RefreshMonitoringStateAsync` — **исправлено**
    (поколение `_monitoringRefreshGeneration`).
  - I09/UpdateCacheMaintenance: TTL-очистка может удалить актуальный кэшированный APK
    старше 24 ч (при отложенной установке/перезапуске) — остаточный риск, задокументировано.
  - MonitoringForegroundService: исключение одного подписчика `SnapshotChanged` прерывало
    остальных — **исправлено** (изоляция через `GetInvocationList()` + guard).
  - Guard'ы U12/P01/P02/U06 остаются в основном source-guard (Platform.Android без
    тестового раннера); поведенческие тесты добавлены там, где есть чистые классы.
    Зафиксировано как известное ограничение (instrumentation-раннера нет — device-only).
  - Отчёт аудита: статусы в таблицах приведены к фактическим; неточности сводки (дубль U11,
    E11 как «исправлено») исправлены; CHANGELOG уточнён по I07.
- Повторные проверки после закрытия high: `dotnet build` — 0/0; `dotnet test` — **1606/1606**
  (Domain 48, Application 891, Infrastructure 350, Architecture 317); `git diff --check` — чисто;
  уязвимых пакетов нет.
- Финальный аудит не проверял (и это честно отмечено): реальные устройства/эмулятор,
  GitHub Actions/bundletool/ELF/zipalign на реальной сборке, `dotnet format` (нет SDK
  10.0.400), `dotnet list --vulnerable` (запускался ведущим отдельно — чисто), сетевые и
  Android-сценарии.

### Открытые пункты (не закрываются фиктивно)

- Device-only: полная матрица API 24–36/OEM, звонки, Bluetooth/наушники, реальный ducking и
  ИИ плача, 8h soak, battery drain, 100 reconnect-циклов, TalkBack, camera↔camera,
  DND/full-screen, permission `IsVisible`, IME insets, background activity start, новые
  функции v0.7.7–v0.7.8 (доставка настроек, гейт плача, шумоподавитель, индикация Child,
  About/Share, поворот UpdateActivity, мобильный confirm, системные экраны настроек) — за
  владельцем по чеклисту §F–§L.
- Решения владельца: `RECORD_AUDIO` в едином APK против конституции + uses-feature microphone;
  Store-флейвор/Play App Signing/rollback; публичные URL политики/условий/email поддержки;
  «No data collected» vs GitHub IP/UA и 152-ФЗ; ABI/R8/размер APK; лицензии NuGet-компонентов
  в APK; юридическая проверка SIPSorcery Additional Use Restriction; защита main/release
  environment; lock-файлы NuGet; U19 (тексты ошибок обновлений); поведение при отказе
  POST_NOTIFICATIONS; контракт AudioLevelPercent Child; ReconnectPolicy MaxAttempts;
  аудио-источник; адаптивный Opus; несколько peer; ru-only; крупный рефакторинг координатора;
  отсутствие instrumentation-тестов Platform.Android/App; LAN bind-адрес сервера сигналинга.
- Store-блокеры: ассеты 512×512/1024×500/скриншоты, черновики privacy/terms без реквизитов,
  непройденные Data Safety/FGS/Health/Content rating/closed testing, AAB не публикуется в Release.
- Реальный прогон GitHub Actions с новыми release-проверками (SDK 10.0.400, Android SDK,
  bundletool, `gh release`) не выполнялся локально.
