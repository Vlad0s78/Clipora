<div align="center">

<img src="docs/images/logo.svg" width="72" alt="">

# Clipora

**Вырезает нужный кусок из длинной записи и сжимает его в несколько раз.**<br>
Перетащите видео, поставьте границы, нажмите «Сохранить».

  <a href="https://github.com/Vlad0s78/Clipora/releases/latest"><img src="https://img.shields.io/github/v/release/Vlad0s78/Clipora?style=flat-square&color=12694A&label=версия" alt="версия"></a>
  <a href="https://github.com/Vlad0s78/Clipora/actions/workflows/ci.yml"><img src="https://img.shields.io/github/actions/workflow/status/Vlad0s78/Clipora/ci.yml?branch=main&style=flat-square&label=сборка" alt="сборка"></a>
  <img src="https://img.shields.io/badge/Windows_11-x64-3D3D3A?style=flat-square" alt="Windows 11 x64">
  <a href="LICENSE"><img src="https://img.shields.io/badge/лицензия-MIT-3D3D3A?style=flat-square" alt="MIT"></a>

[**Скачать**](https://github.com/Vlad0s78/Clipora/releases/latest) · [Возможности](#возможности) · [Видеокарты](#какая-нужна-видеокарта) · [Клавиши](#клавиши) · [English](README.en.md)

</div>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/window-ru-dark.webp">
  <img src="docs/images/window-ru-light.webp" alt="Окно Clipora: видео, таймлайн с выбранным фрагментом и панель сохранения" width="100%">
</picture>

<div align="center">
<sub>Фрагмент на 14 секунд занимал в исходной записи 84 МБ, а сохранился в 12 МБ.</sub>
</div>

## Возможности

### Таймлайн, за который удобно браться

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/timeline-ru-dark.webp">
  <img src="docs/images/timeline-ru-light.webp" alt="Увеличенный таймлайн: ключевые кадры, волна звука и поля времени" width="100%">
</picture>

- **Ручки стоят снаружи фрагмента**, а линия просмотра берётся за флажок на линейке. Они не мешают друг другу, даже когда стоят в одной точке.
- **Масштаб до одного кадра:** <kbd>Ctrl</kbd> + колесо приближает место под курсором, мини-карта показывает, где вы находитесь.
- **Прилипание** к линии просмотра, ключевым кадрам и краям файла. <kbd>Alt</kbd> временно его отключает.
- **Точное время** можно ввести руками: `2:31.20`, `2:31,2` или просто `151,2`.
- **Отмена** любых изменений границ: <kbd>Ctrl</kbd> + <kbd>Z</kbd>.

### Размер известен заранее

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/panel-ru-dark.webp">
  <img src="docs/images/panel-ru-light.webp" alt="Панель сохранения: качество и оценка размера, режим без перекодирования, ход сохранения, итог" width="100%">
</picture>

- **Три уровня качества** вместо битрейтов и профилей: «Как оригинал», «Баланс» и «Меньше размер».
- **Оценка до сохранения.** Clipora сжимает несколько коротких отрывков вашим же кодировщиком и показывает будущий размер.
- **Без перекодирования.** Фрагмент сохраняется за секунды с исходным качеством. Программа сразу говорит, на сколько сдвинется начало.
- **Файл не вырастет.** Если новая копия вышла бы больше исходной, сохранится исходное качество.
- **Звук и субтитры на месте:** все дорожки сохраняются, а лишние можно снять галочкой.

### Несколько файлов за раз

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/queue-ru-dark.webp">
  <img src="docs/images/queue-ru-light.webp" alt="Очередь: первый файл сохранён, второй сохраняется, третий ждёт" width="100%">
</picture>

У каждого файла свои границы, а сохраняются они одной кнопкой. Готовый файл можно сразу скопировать и вставить в чат или в папку.

### И ещё

- **Всё остаётся на компьютере.** Clipora не выходит в сеть, не собирает статистику и не меняет исходный файл.
- **Светлая и тёмная тема** вслед за Windows, русский и английский язык.
- **Меню Проводника:** «Обрезать в Clipora» для одного или нескольких видео.

## Установка

| Файл | Кому подойдёт |
|---|---|
| [`clipora-win64-setup.exe`](https://github.com/Vlad0s78/Clipora/releases/latest) | Обычная установка с ярлыком и пунктом в меню Проводника |
| [`clipora-win64-portable.zip`](https://github.com/Vlad0s78/Clipora/releases/latest) | Распаковать и запустить. Не трогает реестр, хранит всё рядом с собой |

Нужна Windows 11 x64. FFmpeg уже внутри, ставить ничего не надо. Открываются **MP4, MKV, MOV, WebM и AVI**.

## Какая нужна видеокарта

Любая, и даже без неё программа работает. При запуске Clipora проверяет, что умеет ваш компьютер, и берёт первый рабочий вариант:

| Что есть в компьютере | Чем сжимает | Как быстро |
|---|---|---|
| Видеокарта с кодированием **AV1**: GeForce RTX 40 и новее, Intel Arc, Radeon RX 7000 и новее | AV1 | Быстро, процессор почти свободен |
| Видеокарта с кодированием **HEVC**: большинство GeForce, Radeon и встроенных Intel последних лет | HEVC | Быстро, процессор почти свободен |
| Ни того, ни другого | AV1 на процессоре | Медленнее, качество близкое |

Если старая видеокарта не знает новых режимов, Clipora возьмёт упрощённые. Если она занята или не справилась посреди работы, файл досчитает процессор.

> [!NOTE]
> На живом железе проверены GeForce RTX 2060 и работа без видеокарты. Если на вашей что-то идёт не так, [напишите](https://github.com/Vlad0s78/Clipora/issues) и приложите журнал: «Настройки» → «Журнал работы». В нём видно, какие кодировщики доступны и почему. Перед отправкой посмотрите журнал: в нём есть пути к вашим файлам.

<details>
<summary><b>Насколько видно сжатие</b></summary>

<br>

Качество измерено метрикой VMAF, где 100 означает полное совпадение с исходником. Проверялись два ролика 1080p.

| Уровень | HEVC на GeForce RTX 2060 | AV1 на процессоре |
|---|---:|---:|
| Как оригинал | 97,7–99,2 | 96,8 |
| Баланс | 96,7–97,9 | 95,6 |
| Меньше размер | 92,9–93,9 | 92,7 |

Для остальных кодировщиков взяты похожие значения, но они пока не измерены.

Контейнер сохраняется, кроме AVI и WebM: сжатая копия из них пишется в MP4. MOV тоже станет MP4, если видео сжимается в AV1. Звук копируется без изменений, а при смене контейнера, если нужно, переводится в AAC.

</details>

## Клавиши

| Клавиша | Действие |
|---|---|
| <kbd>Пробел</kbd> | Воспроизвести или остановить |
| <kbd>I</kbd> <kbd>O</kbd> | Начало и конец фрагмента у линии просмотра |
| <kbd>J</kbd> <kbd>K</kbd> <kbd>L</kbd> | Назад, стоп, вперёд. Повторное нажатие ускоряет до 8× |
| <kbd>←</kbd> <kbd>→</kbd> | На кадр, с <kbd>Shift</kbd> на секунду |
| <kbd>+</kbd> <kbd>−</kbd> | Масштаб |
| <kbd>Ctrl</kbd> + <kbd>Z</kbd>, <kbd>Ctrl</kbd> + <kbd>Shift</kbd> + <kbd>Z</kbd> | Отменить и вернуть |
| <kbd>Ctrl</kbd> + <kbd>O</kbd> | Открыть файл |

Первые шесть можно заменить в настройках. Раскладка клавиатуры не важна.

## Сборка из исходников

Нужны [.NET SDK 10](https://dotnet.microsoft.com/download) и PowerShell 7.

```powershell
dotnet restore Clipora.sln --locked-mode
pwsh -NoProfile -File src/Clipora.Packaging/scripts/Get-VerifiedMediaTools.ps1 -Development
dotnet build Clipora.sln -c Release --no-restore
dotnet test Clipora.sln -c Release --no-build --no-restore
```

Вторая команда скачивает FFmpeg и сверяет его SHA-256 с [`ffmpeg/PROVENANCE.json`](ffmpeg/PROVENANCE.json): в репозитории этих файлов нет. Устройство проекта описано в [CLAUDE.md](CLAUDE.md), история изменений в [CHANGELOG.md](CHANGELOG.md).

---

<div align="center">
<sub>
<a href="LICENSE">Лицензия MIT</a> · <a href="THIRD_PARTY_NOTICES.md">Сторонние компоненты</a> · C#, WinUI 3, FFmpeg<br>
Кадры на снимках: Big Buck Bunny (peach.blender.org) и Tears of Steel (mango.blender.org), © Blender Foundation, CC BY 3.0
</sub>
</div>
