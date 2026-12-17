# Спека: ужесточение guard-тестов Phase 1.3 (доступность и disabled-состояние кнопок)

**Статус:** выполнено (guard-тесты Phase 1.3 реализованы; ожидаемые числа тестов в плане — исторические вехи, актуальный gate — 795/795, см. CHANGELOG/TASK).
**Ветка:** `feature/gold-standard`
**Файл тестов:** `tests/BabyMonitor.Architecture.Tests/ScreenRedesignTests.cs` (только тесты, production не менять, не коммитить).

## 1. Карточки ролей — точное соответствие background

Тест `Главные_карточки_ролей_кликабельны` должен требовать:
- `@+id/role_child` → `android:background="@drawable/bg_role_child"`;
- `@+id/role_parent` → `android:background="@drawable/bg_role_parent"`.

Приём `@drawable/bg_card` и перекрёстное `bg_role_child`/`bg_role_parent` недопустимы.
Фактические layout уже используют `bg_role_*`, поэтому ужесточённый тест остаётся зелёным.

## 2. Доступность ProgressBar для TalkBack

Тест `Прогрессбары_доступны_для_TalkBack`: для каждого `ProgressBar` во всех `activity_*.xml`
выполняется одно из условий:
- `android:importantForAccessibility="no"` (атрибут элемента или attr `android:importantForAccessibility`), либо
- непустой `android:contentDescription` (атрибут элемента или attr).

Ожидаемо сейчас FAIL на `pairing_progress` и `monitoring_progress` (2 нарушения).

## 3. Видимое disabled-состояние кнопок

Тест `Кнопки_имеют_видимое_disabled_состояние`:
- `values/styles.xml`: `Widget.BabyMonitor.Button` → `android:textColor=@color/button_text_on_primary`;
  `.Secondary` и `.Text` → `@color/button_text_primary`;
- `Resources/color/button_text_on_primary.xml` и `Resources/color/button_text_primary.xml` существуют,
  корень `selector`, есть item с `android:state_enabled="false"` и хотя бы один item без этого условия
  или со `state_enabled="true"`;
- в каждом `Resources/drawable/bg_button_primary.xml`, `bg_button_secondary.xml`, `bg_button_text.xml`
  есть (в `selector`) элемент с `android:state_enabled="false"`.

Сейчас файлов color нет и drawable — только `ripple`, поэтому тест FAIL.
