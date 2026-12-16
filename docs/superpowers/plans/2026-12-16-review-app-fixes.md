# План: исправление замечаний ревью (App/Composition/документация)

## 1. EdgeToEdgeInsets + PairingActivity IME
- Убрать двойной отступ над клавиатурой: в `EdgeToEdgeInsets.Apply` на API 30+ выставлять
  `SoftInput.AdjustNothing`, чтобы IME не ресайзил окно (ёрл-to-ёрл на 35+ и `SetDecorFitsSystemWindows(false)`
  на 30–34), а единственным источником нижнего отступа IME был ручной listener.
- В манифесте/атрибуте `PairingActivity` убрать `WindowSoftInputMode = SoftInput.AdjustResize`
  (реализовать через `Window.SetSoftInputMode` в `Apply`, атрибут заменить на `AdjustNothing` для единообразия).
- На API < 30 helper возвращается сразу — поведение `AdjustResize` от системного decor сохраняется через
  `Window.SetSoftInputMode(AdjustResize)` (иначе на 24–29 клавиатура не поднимет поле). Выставить явно.
- Guard-тест `Поле_вставки_не_перекрывается_клавиатурой_на_pairing` не ослаблять: проверять,
  что на API 30+ не используется Resize вместе с ручным IME (или проверять helper).

## 2. MonitoringActivity Stop-диалог async void
- Заменить `async (_, _) => { ...; await ...; }` на `(_, _) => _ = ExecuteAsync(...)`:
  `ExecuteAsync` уже ловит `OperationCanceledException` и `Exception` с `Log.Warn`, исключения наблюдаемы.
- Убедиться, что ошибка до первого await (внутри `ExecuteAsync` её нет) — `ExecuteAsync` ловит всё.

## 3. MonitoringActivity battery status при null/пустом PackageName
- Проверять `PackageName is { Length: > 0 }`; при отсутствии — нейтральный текст.
- Найти существующую нейтральную строку или добавить аккуратно `monitoring_battery_status_unknown`
  (по образцу строк проекта).

## 4. UpdateViewModel обязательный installNotCompletedMessage
- Сделать параметр обязательным (убрать `= null` и `?`), обновить вызовы (`UpdateComposition` уже передаёт).
- Задать fallback в `ApplyInstallOutcome`, если сообщение пустое — не оставлять `_errorMessage=null`
  при `Failed`, чтобы пустой ошибки не было никогда.

## 5. MediaSessionFactory частичное создание ресурсов
- Обернуть создание зависимостей в try/catch: при исключении освобождать `codec` (`Dispose`) и
  `connectivity` (`DisposeAsync`), созданные до сбоя; успешный путь не трогать, переданные в
  `MonitoringMediaSession` не освобождать (владеет сессия).

## 6. ThemeResourcesTests guard
- Явный список экранов (MainActivity, MonitoringActivity, PairingActivity, UpdateActivity,
  DiagnosticsActivity) с их layout-файлами.
- Запрет `fitsSystemWindows=true` сохранить; проверку `EdgeToEdgeInsets.Apply(this)` сделать по
  регулярному выражению, допускающему форматирование.

## 7. device-test-checklist-v0.3.0.md
- Добавить завершающий перенос строки (LF).
