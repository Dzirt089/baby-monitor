# Device-прогон 2026-12-17 (Huawei MIS-LX9, Android 12, API 31)

**Условие прогона:** доступно **одно** физическое устройство (владелец сообщил «Нет второго устройства»).
Парные сценарии (сопряжение по QR двух телефонов, Parent+Child мониторинг, звонок на втором
устройстве, ducking с реальным плеером через media-поток, 100 reconnect-циклов, 8h soak,
media-only alarm) **NOT RUN** — без второго устройства не воспроизводимы и не заявляются PASS.
Ниже — только то, что реально проверено на одном устройстве; скриншоты/логи не коммитятся.

## Окружение

| Что | Значение |
|---|---|
| Устройство | HUAWEI MIS-LX9, Android 12 (API 31), 1224×2776, density 540, ABI arm64-v8a |
| Сборка | Release APK `io.github.dzirt089.babymonitor-Signed.apk`, versionName 0.6.0, versionCode 600, minSdk 24, targetSdk 36 |
| SHA-256 APK | `16f9af8a57b2c2c6e6848ff135e33c91578b7249d0c1652feeb372e6255bfac6` |
| adb | платформенные инструменты 37.0.4 (winget Google.PlatformTools) |
| Установка | старая 0.5.0 удалена (другая подпись), Release установлен через `adb install`; `pm clear` перед UI-прогоном |

## Результаты

| Пункт чеклиста | Статус | Evidence / замечание |
|---|---|---|
| Установка Release APK, первый запуск | PASS (после фикса) | Первый запуск упал: `NotSupportedException` активации `MonitoringForegroundService` (JNI) из-за `new AndroidNotificationPolicyAccess(this)` в конструкторе. Исправлено: адаптер создаётся лениво в `OnCreate`; после пересборки MainActivity открывается без crash (`logcat -b crash` пуст). |
| APK: assets + native libs | PASS | `tar -tf`: `assets/cry_yamnet_int8.onnx`, `assets/cry_labels.txt`, `lib/arm64-v8a/libonnxruntime.so` + `libonnxruntime4j_jni.so`. `zipalign -c -P 16 -v 4` — Verification successful. |
| F27 — TalkBack-доступность карточек ролей | PASS (насколько видно в UI-дампе) | `uiautomator dump` Home: у контейнеров `role_child`/`role_parent` нет `content-desc`; TalkBack читает дочерние `Я ребёнок` + `Телефон у ребёнка: использует только микрофон…` и `Я родитель` + `…только динамик…`. Карточки кликабельны. |
| F31 — onboarding-приватность | PASS | Home: текст содержит «Без аккаунта и облака: звук идёт напрямую по Wi-Fi и не записывается». |
| F22/F30 — Pairing шаги и тексты | PASS (Child и Parent, до подтверждения) | Child Idle/Waiting: «Шаг 1 из 2», подсказка «Покажите этот QR-код…»; Parent Idle: «Шаг 1 из 2», hint поля «Вставьте текст QR-кода», пояснение «Если камера не сработала, вставьте текст QR-кода в поле ниже.». |
| F21 — Back/Home в Idle сопряжения | PASS | ActionBar Home на экране ребёнка закрывает Pairing и возвращает MainActivity; системный Back в Idle также. Сценарий Back во время busy-flow на устройстве не воспроизводился (нужен второй телефон) — NOT RUN. |
| Pairing: невалидный QR без crash | PASS | Вставка `bm-pair-invalid-test` + «Применить»: статус «Сопряжение не завершено», понятная ошибка «QR-код сопряжения повреждён или не поддерживается.», crash-буфер пуст. |
| F18/D6 — DND/full-screen: доступ и деградация | PASS (частично) | `dumpsys package`: `ACCESS_NOTIFICATION_POLICY granted=true`, `USE_FULL_SCREEN_INTENT granted=true` (в этой прошивке по умолчанию). Канал `babymonitor_monitoring` создаётся с `mImportance=2`, `mBypassDnd=false`. Alarm-канал (`babymonitor_parent_alarm_v2`) и его `mBypassDnd=true` появляются только после запуска Parent-мониторинга → **NOT RUN** (нет второго устройства); реальный звук/вибрация/DND-обход/full-screen intent — NOT RUN. |
| F28/F29/F33/F35 — строки, обновления, сервис | PASS (частично) | UpdateActivity: «Текущая версия: 0.6.0», «Проверьте наличие обновлений», «Обновления скачиваются только по Wi-Fi; установку подтверждает пользователь.»; crash-буфер пуст. Диагностика/прогресс %/озвучка вех — NOT RUN (нет активной сессии). Сервисные строки резолвятся (сервис создаётся, `mFgServiceShown` обновляется) — PASS на уровне создания. |
| F19/F20/F25 — активная сессия, role mismatch | NOT RUN | Нет активной сессии без сопряжения; уведомление/баннер не проверить. |
| F23/F24/F34 — ночной режим, Child-уровень, проверка звука | NOT RUN | Требуют активной Parent/Child-сессии. |
| F26 — ActionBar insets / edge-to-edge | PASS (API 31, после фикса) | Найден и исправлен баг: `EdgeToEdgeInsets` паддил `DecorView`, но возвращал unconsumed insets → `ActionBarOverlayLayout` повторно сдвигал ActionBar (top 296 вместо 148), перекрывая верх контента и обрезая заголовки Home/Pairing. После возврата `WindowInsets.Consumed` и переустановки APK: Home/Pairing/Update `action_bar_container=[0,148][1224,337]`, `content=[0,337][1224,2776]`, заголовки и тексты видны полностью; Home прокручивается до `Обновления` и `media_note`. API 35–36 на другом устройстве — NOT RUN. |
| F09 — audio source | NOT RUN | Требует реального захвата с двумя устройствами. |
| D14/F42 — оффлайн-ИИ и телеметрия | PARTIAL | Модель/метки в APK есть, `libonnxruntime.so` на месте (см. выше); сетевых загрузок модели нет по guard-тестам. Инференс на живом аудио/авиарежиме — NOT RUN (нужен media-поток). |
| F36/F37/F38/F39/F40 — звонок, BT, 100 циклов, 8h soak, батарея, media-only alarm | NOT RUN | Требуют двух устройств / длительного прогона; владелец сообщил, что второго устройства нет. Одно устройство: батарея 48 %, 30.0 °C на момент проверки (без soak). |
| F06/F10 — звонок и ducking на реальном плеере | NOT RUN | Требуют двух устройств и живой сессии. |
| F41 — несколько trusted peer | NOT RUN | Требует двух сопряжений. |

## Замечания/риски, найденные в прогоне

- **Блокер (исправлен)**: `MonitoringForegroundService` не активировался (JNI `NotSupportedException`) из-за создания `AndroidNotificationPolicyAccess` в конструкторе. Коммит: «fix(android): отложенная инициализация DND-адаптера сервиса». Требует ревью и прогона на устройствах с API 24–36.
- **Особенность прошивки Huawei**: `ACCESS_NOTIFICATION_POLICY` и `USE_FULL_SCREEN_INTENT` уже `granted=true` по умолчанию (в `dumpsys package`), в отличие от AOSP/пикселей, где это special access. Нужно проверить на AOSP-устройстве сценарий «без доступа».
- **Не проверено из-за одного устройства**: все парные сценарии, сон/Doze/8h, звонок, ducking, alarm, 100 reconnect-циклов. Их надо прогнать при наличии второго телефона; до этого статус в аудите — «device-only — ожидает оборудования».

## Команды для повторного прогона (при подключённом adb)

```powershell
$adb = 'C:\Users\teho19\AppData\Local\Microsoft\WinGet\Packages\Google.PlatformTools_Microsoft.Winget.Source_8wekyb3d8bbwe\platform-tools\adb.exe'
& $adb install -r src\BabyMonitor.App\bin\Release\net10.0-android\io.github.dzirt089.babymonitor-Signed.apk
& $adb shell monkey -p io.github.dzirt089.babymonitor 1
& $adb shell am start -n io.github.dzirt089.babymonitor/crc647f358c6e3b3df6ac.MainActivity
& $adb shell uiautomator dump /sdcard/window.xml; & $adb shell cat /sdcard/window.xml
& $adb logcat -d -b crash -t 50
```
