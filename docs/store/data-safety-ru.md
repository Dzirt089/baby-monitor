# Data Safety: «Радионяня»

> Черновик. **Форма Data Safety не отправлена — owner-gated** (заполнение и отправка в магазине
> выполняются владельцем после выбора магазина). Данные соответствуют фактическому поведению
> кода и manifest.

## Ключевые ответы формы

- **No data collected** — приложение не собирает данные пользователя.
- **No data shared** — приложение не передаёт данные третьим лицам.
- Локальные данные (trusted store, настройки автообновления) не покидают устройство.
- Микрофон и камера не сохраняются и не отправляются.
- Интернет используется только для обновлений с GitHub Releases.

## Таблица: разрешение/доступ → назначение → collected/shared

| Разрешение / доступ | Назначение | Collected / Shared |
|---|---|---|
| `RECORD_AUDIO` | Микрофон только в роли Child; аудио передаётся Parent по локальной Wi-Fi | No — не собирается, не сохраняется |
| `CAMERA` | Сканирование QR при сопряжении; кадры обрабатываются на устройстве | No — не собирается, не сохраняется |
| `POST_NOTIFICATIONS` | Постоянное уведомление о работе мониторинга | No |
| `FOREGROUND_SERVICE` | Работа мониторинга в фоне | No |
| `FOREGROUND_SERVICE_MICROPHONE` | FGS-тип microphone (роль Child) | No |
| `FOREGROUND_SERVICE_MEDIA_PLAYBACK` | FGS-тип mediaPlayback (роль Parent) | No |
| `ACCESS_LOCAL_NETWORK` | Связь в локальной Wi-Fi-сети | No |
| `CHANGE_WIFI_MULTICAST_STATE` | Обнаружение устройств (NSD/mDNS/multicast) | No |
| `ACCESS_NETWORK_STATE` | Состояние сети | No |
| `INTERNET` | Проверка/скачивание обновлений с GitHub Releases | No |
| `REQUEST_INSTALL_PACKAGES` | Установка подписанного APK обновления через системный диалог | No |

## FGS declarations

- **microphone** — `FOREGROUND_SERVICE_MICROPHONE`, назначение: мониторинг ребёнка (Child),
  в том числе при выключенном экране.
- **mediaPlayback** — `FOREGROUND_SERVICE_MEDIA_PLAYBACK`, назначение: воспроизведение звука
  (Parent), в том числе при выключенном экране.

## Риски для магазина

- `REQUEST_INSTALL_PACKAGES` и автообновление из GitHub Releases могут конфликтовать с
  политикой магазина (Google Play). Решение о флейворе/поведении — owner-gated.
- **Play App Signing** меняет сертификат подписи; side-load автообновление может перестать
  принимать обновления (подпись не совпадёт).
- `INTERNET` используется только для обновлений с GitHub Releases — это надо указать в
  формах магазина.

## Примечания

- **Форма не отправлена, owner-gated.**
- Сверять ответы формы с фактическим manifest перед отправкой.