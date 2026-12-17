# План: guard-тесты Phase 1.3 — TalkBack ProgressBar и disabled-состояние кнопок

**Статус:** выполнено (guard-тесты Phase 1.3 реализованы; ожидаемые числа тестов — исторические вехи, актуальный gate — 795/795, см. CHANGELOG/TASK).
**Спека:** `docs/superpowers/specs/2026-12-15-screen-redesign-a11y-disabled-tests.md`
**Ветка:** `feature/gold-standard`
**Ограничение:** только тесты; production не менять; не коммитить. Правка подгоняет тесты под требуемые FAIL-условия.

## Шаги

1. Ужесточить `Главные_карточки_ролей_кликабельны` в `ScreenRedesignTests.cs`:
   для пары карточек требовать точный ожидаемый background `@drawable/bg_role_child` / `@drawable/bg_role_parent`.
2. Добавить `Прогрессбары_доступны_для_TalkBack`: перебор всех `ProgressBar` в `activity_*.xml`,
   проверка `importantForAccessibility="no"` ИЛИ непустого `contentDescription` (атрибут или attr).
   Ожидаемый результат: FAIL с 2 нарушениями (`pairing_progress`, `monitoring_progress`).
3. Добавить `Кнопки_имеют_видимое_disabled_состояние`:
   - проверка `android:textColor` стилей `Widget.BabyMonitor.Button`, `.Secondary`, `.Text`;
   - проверка `Resources/color/button_text_on_primary.xml`, `button_text_primary.xml` (наличие, корень `selector`, item `state_enabled=false` и хотя бы один item без этого или с `true`);
   - проверка `bg_button_primary/secondary/text.xml` на `selector` item с `android:state_enabled="false"`.
   Ожидаемый результат: FAIL.
4. Запуск:
   `dotnet test D:\Harness\Work-1\baby-monitor-gold-standard\tests\BabyMonitor.Architecture.Tests\BabyMonitor.Architecture.Tests.csproj --filter "FullyQualifiedName~ScreenRedesignTests" -v:q`
   из workdir `C:\Users\teho19\AppData\Local\Temp\gigatool\sdk11`.
5. Проверить статус: ужесточённый тест PASS, два новых FAIL; git status — без коммита.
