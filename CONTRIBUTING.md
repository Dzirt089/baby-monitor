# Contributing — участие в разработке «Радионяни»

Спасибо за интерес к проекту. Это Android-приложение на .NET for Android; правила кода и проверок
— в [MOBILE.md](MOBILE.md) (обязательный источник), процессные триггеры — в [AGENTS.md](AGENTS.md),
подробный гайд — в [AGENTS_baby_monitor.md](AGENTS_baby_monitor.md). `backend.md` — исторический
шаблон микросервиса, к этому проекту **не применяется**.

## Перед началом

- Прочитайте [MOBILE.md](MOBILE.md) целиком (особенно §1 границы, §2 зависимости, §3 Android,
  §4 стиль, §6 тесты и проверки) и [.specify/memory/constitution.md](.specify/memory/constitution.md).
- Посмотрите открытые Issues и существующие ADR в [docs/architecture/adr/](docs/architecture/adr/).
- Не добавляйте новые NuGet-пакеты без проверки необходимости, лицензии, Android-совместимости и
  security history (MOBILE.md §1); версии — только в `Directory.Packages.props`. Lock-файлы NuGet
  не включены (требуется перегенерация под CI SDK 10.0.400 — решение владельца).
- Не меняйте `ApplicationId`, signing secrets/keystore, теги/релизы без явного решения владельца.
- Уязвимости сообщайте приватно по [SECURITY.md](SECURITY.md), не через публичный Issue.

## Процесс PR

1. Ветка от `main` (или от согласованной базовой ветки), один логический change на PR.
2. Для изменения поведения — **сначала падающий тест**, затем код; тест не переписывайте, чтобы
   он стал зелёным. Негативные сценарии (нет прав, повтор, отмена, таймаут, чужие данные, гонка,
   ошибка адаптера) обязательны.
3. Обновляйте документацию/ADR при изменении публичного контракта, протокола, permissions,
   manifest, эксплуатации; пользовательские строки — в `Resources/values/strings.xml`.
4. Заполните [.github/PULL_REQUEST_TEMPLATE.md](.github/PULL_REQUEST_TEMPLATE.md), укажите, что не
   проверено и почему (SDK/эмулятор/устройство).
5. Дождитесь зелёного CI и ревью; замечания BLOCKER/MAJOR устраните до merge.
6. PR не создаёт и не двигает теги и не публикует релизы; релиз — только владелец/делегированный
   агент по `docs/operations/release-runbook.md`.

## Обязательные quality gates (MOBILE.md §6)

Локально перед PR (нужный SDK — из `global.json`, Android workload, JDK 17+):

```powershell
dotnet restore BabyMonitor.slnx
dotnet build BabyMonitor.slnx -c Release
dotnet test BabyMonitor.slnx --no-build -c Release
dotnet format BabyMonitor.slnx --verify-no-changes --no-restore
dotnet list BabyMonitor.slnx package --vulnerable --include-transitive
```

- Build Release — **0 warnings / 0 errors** (warnings as errors, анализаторы и
  `EnforceCodeStyleInBuild=true`).
- Все тесты зелёные, включая `BabyMonitor.Architecture.Tests` (направление зависимостей,
  manifest/permissions, приватность логов, ресурсы/доступность, запрет `async void` в
  library-проектах, store/release guards).
- Coverage gate 60% (line coverage Domain/Application/Infrastructure; App/Platform.Android
  исключены и проверяются architecture guard-тестами) выполняется в CI и release verify.
- `dotnet format` доступен только при наличии SDK из `global.json`; если проверка недоступна,
  честно укажите это в PR.
- Architecture tests требуют предварительного build (merged manifest/ресурсы); точечный запуск:
  `dotnet test tests/BabyMonitor.Architecture.Tests/BabyMonitor.Architecture.Tests.csproj -c Release`.

## Стиль и границы

- Следуйте [MOBILE.md](MOBILE.md) §2–§5 и `.editorconfig`: file-scoped namespaces, 4 пробела,
  Allman, `_camelCase` у приватных полей, `sealed`, nullable, `ArgumentNullException.ThrowIfNull`,
  XML-доки на русском для публичных/нетривиальных контрактов, имена типов/членов — английские,
  пользовательский текст и документация — русские.
- Domain → только BCL; Application → Domain; Infrastructure → Application/Domain;
  Platform.Android → Application/Infrastructure; App → Application/Infrastructure/Platform.Android.
  Android-типы не протекают в Application/Domain; composition root — в `App/Composition`.
- Аудио не записывается/не логируется/не уходит в интернет; секреты, pairing token, private key,
  полный fingerprint, IP, имя ребёнка и аудио не попадают в логи.
- Permissions — минимальные и по роли (Parent не запрашивает `RECORD_AUDIO`); изменения manifest
  сопровождаются guard-тестом и обновлением `docs/store/data-safety-ru.md` и
  `docs/legal/privacy-policy-ru.md`.
- Без TODO/FIXME/заглушек, мёртвого кода и scope creep; без секретов и машинных путей в diff.
- Комментарии объясняют «почему»/инвариант/workaround, а не пересказывают код.

## Документация и changelog

- `CHANGELOG.md` обновляется для выпущенных пользовательских изменений (формулировки — честные,
  без заявлений о непроверенном на устройстве).
- Архитектурные решения — новым ADR по шаблону `docs/architecture/adr/0000-template.md`.
- Security-модель и store/legal документы синхронизируются с фактическим manifest/кодом.

## Лицензия

Внося вклад, вы соглашаетесь, что он распространяется под лицензией проекта (MIT, см.
[LICENSE](LICENSE)), если явно не указано иное.
