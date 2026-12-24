# Чек-лист ассетов для магазина

> Черновик. Ассеты готовятся владельцем на другой машине; публикация — owner-gated.

## Что нужно подготовить

- **Иконка 512×512** PNG (без прозрачности/по требованиям магазина). Источник — существующие
  adaptive mipmap/PNG (см. ниже); подготовить на другой машине из текущего иконного набора.
- **Feature graphic 1024×500** (1024x500) — баннер для страницы магазина.
- **2–8 скриншотов телефона** — реальные скриншоты с устройств или эмулятора на другой машине.
  **Не использовать фейковые/синтетические скриншоты.**
- **Тексты и локализация** — название, короткое/полное описание (см.
  [listing-ru.md](listing-ru.md)).
- Проверка **контраста** и **тёмной темы** (в приложении есть светлая и тёмная палитра:
  `values/colors.xml` и `values-night/colors.xml`).

## Что уже есть в репозитории

- `src/BabyMonitor.App/Resources/mipmap-mdpi|hdpi|xhdpi|xxhdpi|xxxhdpi/` — `appicon.png`,
  `appicon_foreground.png`, `appicon_background.png`, `appicon_monochrome.png`.
- Adaptive icon: `mipmap-anydpi-v26/appicon.xml` (background+foreground) и
  `mipmap-anydpi-v33/appicon.xml` (добавляет monochrome).
- Иконка приложения в manifest: `android:icon="@mipmap/appicon"` и
  `android:roundIcon="@mipmap/appicon"` (заданы в `src/BabyMonitor.App/AndroidManifest.xml`).

## Чего нет (нужно подготовить)

- Store-ассеты: иконка 512×512, feature graphic 1024×500, скриншоты телефона.
- Контактный email/сайт поддержки (owner-gated; контакт сейчас — GitHub Issues).
- Реальные скриншоты интерфейса (снимаются на устройстве/эмуляторе на другой машине).