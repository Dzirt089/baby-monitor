# MOBILE.md — правила кода мобильного приложения «Радионяня»

Это Android-приложение на .NET for Android, а не микросервис. `backend.md` — шаблон
микросервиса (SQL Server/T-SQL, EF Core, IIS, Razor/WPF, Docker), его правила к этому проекту
не применяются. Обязательные источники правил в порядке приоритета:

1. Прямое указание владельца в текущей задаче.
2. `AGENTS_baby_monitor.md` — подробный гайд проекта.
3. `.specify/memory/constitution.md` — приватность, роли, границы зависимостей, надёжность.
4. Этот файл — краткие правила кода и проверок для мобильного проекта.
5. Принятые решения в `DECISIONS.md` и существующие контракты в коде.
6. Существующий стиль ближайшего корректного файла и рекомендации .NET/Android.

Если задача противоречит безопасности, приватности, направлению зависимостей или роли
Child/Parent — не обходить правило молча: описать конфликт, предложить безопасный вариант и
задать один конкретный вопрос.

## 1. Продукт и границы

- Один APK, роли Child/Parent строго асимметричны: Child — только микрофон и передача,
  Parent — только приём и воспроизведение. Parent не запрашивает и не открывает микрофон.
- Только локальная Wi-Fi LAN; аудио не пишется на диск, не логируется, не уходит в интернет
  и не попадает в телеметрию/отчёты.
- Не расширять MVP без отдельного решения владельца. Не добавлять новые NuGet-пакеты без
  проверки необходимости, лицензии, Android-совместимости и security history.
- Не использовать `Xamarin.Google.Android.Material`, AppCompat, AutoMapper, MediatR, FluentValidation,
  service locator и скрытые глобальные синглтоны без отдельного решения.

## 2. Слои и зависимости (non-negotiable)

```text
Domain -> ничего, кроме BCL
Application -> Domain
Infrastructure -> Application, Domain
Platform.Android -> Application, Infrastructure
App -> Application, Infrastructure, Platform.Android
```

- Domain/Application не содержат Android, WebRTC, SIPSorcery, NSD, JSON, файлов, `ILogger`, DI.
- Android-типы (`Activity`, `Service`, `AudioRecord`, `AudioTrack`, `Context`, `View`) не
  протекают в Application/Domain.
- Activity/Service не хранят View/ViewModel/Activity-ссылки в долгоживущих объектах.
- Бизнес-логика — в Application/Domain; Activity только связывает View и команды модели.
  Composition root — в `App/Composition`.
- Ожидаемые отказы — типизированный `Result`/`Error`, а не исключение. Исключения допустимы
  для нарушения инварианта (`DomainException`) и перехватываются на границе адаптера.

## 3. Android и жизненный цикл

- UI thread не блокируется: никакого ввода-вывода, аудио, сети, `Task.Wait`/`.Result` и тяжёлых
  вычислений в `OnCreate`/`Render`/обработчиках. Аудио-циклы — только на рабочих потоках.
- `async void` допустим только для настоящих UI-обработчиков событий и всегда с `try/catch`.
  Асинхронная инициализация экрана — `async Task` с владельцем/полем, как в `MonitoringActivity`.
- Любая длительная операция получает `CancellationToken`, привязанный к жизни экрана/сессии.
  В `OnDestroy` отменяются токены, отписываются события и освобождаются ресурсы.
- Fire-and-forget без владельца, наблюдения ошибок и управляемого lifetime запрещён.
- Пустой `catch` запрещён. Ошибки на UI/адаптерной границе логируются безопасно (тип исключения
  или код, без секретов/PII/аудио) и не роняют экран.
- Permissions — минимальные и только по роли/runtime path: `RECORD_AUDIO` не запрашивается у
  Parent; `CAMERA` нужна только pairing; `FOREGROUND_SERVICE` типы соответствуют роли.
- Foreground service запускается только явным действием пользователя при видимой Activity;
  после reboot микрофон сам не стартует; notification показывает роль/состояние/Stop.
- Manifest: `allowBackup=false`, cleartext запрещён, внутренние Activity/receiver/service —
  `exported=false`; `MainActivity` — launcher/exported; опасные permissions не добавляются.
- Пользовательские строки — в `Resources/values/strings.xml`, не хардкодить в Activity/UI.
  Платформенные ограничения (например, Service без доступа к ресурсам App) фиксировать явно.
- Темы/цвета — токенами, светлая и тёмная палитра; ресурсы должны проходить guard-тесты.
  Touch targets ≥ 48dp, у интерактивных элементов есть contentDescription/подпись, TalkBack
  не читает сырые технические коды и enum-имена.
- Учитывать API 24–36: edge-to-edge/системные отступы, `windowLightStatusBar`, scoped storage,
  foreground restrictions, notification permission Android 13+, поведение OEM.

## 4. C#/.NET стиль

- Nullable reference types включены; warnings as errors; `EnforceCodeStyleInBuild=true`.
- File-scoped namespaces, 4 пробела, скобки Allman, `_camelCase` у приватных полей (см. `.editorconfig`).
- `sealed` везде, где класс не предназначен для наследования.
- `ArgumentNullException.ThrowIfNull` и другие guard APIs на публичных границах.
- Наружу — immutable/read-only контракты, не изменяемые `List<T>` и не pooled buffers.
- `.Result`, `.Wait()`, sync-over-async запрещены. `SemaphoreSlim.Wait(0)` как неблокирующая
  проверка допустим и не является sync-over-async.
- `ConfigureAwait(false)` — в library-проектах, если это не ломает контекст; механически в
  UI-flow не добавлять.
- `DateTime.Now`/`UtcNow` напрямую запрещены — только инжектированный `TimeProvider`.
- Магические строки/числа — в именованные константы/options. Не оставлять мёртвые поля,
  неиспользуемые ресурсы, закомментированный код, TODO/FIXME/заглушки.
- Комментарии объясняют «почему»/инвариант/workaround, а не пересказывают код.
- Публичные и нетривиальные внутренние контракты — с XML-доками на русском.
- Имена типов/членов — английские; пользовательский текст и документация — русские.
- Не добавлять анализаторы/пакеты ради галочки. Встроенные анализаторы .NET включаются
  осознанно: правила, конфликтующие с конвенцией проекта, подавляются точечно с причиной.

## 5. Аудио, сеть, надёжность

- Audio pipeline: bounded buffers, без бесконечного накопления задержки, без записи PCM/Opus.
- Audio focus и route changes обязательны для Parent; capture silenced, playback underrun и
  отсутствие media packets диагностируются раздельно.
- Reconnect policy — один объект с exponential backoff/jitter и лимитом; retry loops принимают
  `CancellationToken`; heartbeat control и media health проверяются независимо.
- «WebRTC connected» не равно «пользователь слышит звук». Тревога Parent не зависит от Child.
- После stop/dispose все фоновые задачи, таймеры, callbacks и аудио-ресурсы завершаются.
- Логи — на границах адаптеров/use case, structured/source-generated на hot paths; без pairing
  token, private key, полного fingerprint, IP, имени ребёнка и аудиоданных.

## 6. Тесты и проверки

- Каждое изменение поведения сопровождается тестом; сначала падающий тест, затем код.
  Тест не переписывается, чтобы стать зелёным.
- xUnit; имена тестов — сценарий + ожидание (русский стиль допустим). Hand-written fakes;
  `TimeProvider` внедряется и в тестах детерминированный.
- Негативные сценарии обязательны: нет прав, повторный вызов, отмена, таймаут, чужие данные,
  гонка/поздний callback, ошибка адаптера.
- Не использовать reflection там, где есть публичный API; не подменять поведенческие проверки
  проверкой подстрок, если можно проверить контракт/результат.
- Architecture tests — обязательный gate: направление зависимостей, manifest/permissions,
  приватность логов, ресурсы/доступность, запрет `async void` в library-проектах.
- Quality gates перед завершением задачи:
  - `dotnet build BabyMonitor.slnx -c Release` — 0 warnings/0 errors;
  - `dotnet test BabyMonitor.slnx --no-build -c Release` — все тесты зелёные;
  - `dotnet format BabyMonitor.slnx --verify-no-changes --no-restore` (если доступен нужный SDK);
  - `dotnet list BabyMonitor.slnx package --vulnerable --include-transitive`;
  - architecture tests и проверка manifest/ресурсов.
- Если проверка недоступна (SDK/Android SDK/эмулятор/устройство), честно указать, что не
  запускалось и почему. Device-сценарии считаются проверенными только после реального прогона.
