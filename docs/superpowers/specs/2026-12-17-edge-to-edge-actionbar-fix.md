# Edge-to-edge: consumed insets на DecorView (fix обрезки текста)

## Проблема (устройство Huawei MIS-LX9, Android 12 / API 31)
После Task 20 `EdgeToEdgeInsets` применяет `WindowInsets` как padding к `DecorView`, но
возвращает исходные `insets` без потребления. На API 30+ платформенный
`ActionBarOverlayLayout` (`decor_content_parent`) получает те же insets и повторно сдвигает
`action_bar_container` вниз: action bar оказывается на `[0,296][1224,485]` вместо `[0,148][1224,337]`
и перекрывает верх контента (`[0,337]`): заголовок «Радионяня» (и статус на экране сопряжения)
обрезан сверху.

## Решение
В `WindowInsetsListener.OnApplyWindowInsets` после `view.SetPadding(...)` вернуть
`WindowInsets.Consumed` (API 30+), чтобы insets не всплывали в платформенный
`ActionBarOverlayLayout`; на API <30 listener не устанавливается (`Apply` выходит раньше).

## Проверка
- Guard-тест в `ScreenRedesignTests`: исходник содержит возврат `WindowInsets.Consumed`.
- Build Release 0/0, полный `dotnet test` зелёный.
- На устройстве: `action_bar_container` `[0,148][1224,337]`, `content` `[0,337]`, заголовок
  `title` полностью виден; проверить Home и Pairing.
