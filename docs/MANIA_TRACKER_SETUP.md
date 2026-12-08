# Настройка ManiaTracker API

Режим **ManiaTracker API** показывает MSD и DAN выбранной онлайн-карты osu!mania на текущей скорости. Выбор карты приходит из запущенного **osu!lazer**, оценки загружаются с Mania Tracker. Для чтения оценок карты нужен ключ Mania Tracker. Отдельная настройка **osu! API** нужна, если вы хотите видеть MSD и DAN своего последнего прохождения.

## 1. Установите приложение и выберите источник

| Платформа | Пакет | Что сделать |
|---|---|---|
| Windows x64 | `win-x64.zip` | Распакуйте архив, запустите `Mania Map Analyzer Overlay.exe` и выберите **ManiaTracker API** в разделе **Настройки → Источник данных**. Лаунчер сам перезапустится и вернёт вас в настройки. Под источником появится кнопка **Ключ API**. |
| Mac с чипом Apple | `osx-arm64.zip` | Распакуйте архив и перенесите `Mania Map Analyzer Overlay.app` в «Программы». Источник **ManiaTracker API** уже выбран. |
| Linux x64 | `linux-x64.tar.gz` | Распакуйте архив и запустите лаунчер с ключом по инструкции в разделе 2. Выберите **Настройки → Источник данных → ManiaTracker API**. При перезапуске лаунчер унаследует ключ. Для окна может понадобиться системный WebKitGTK 4.1. |

Для всех платформ нужен **osu!lazer 2026.1115.0 или новее**. Для запуска сборки Mac с ad-hoc подписью может понадобиться разрешение **«Всё равно открыть»** в разделе «Конфиденциальность и безопасность» после первой попытки запуска. [Установка на macOS](MACOS.md)

## 2. Получите ключ Mania Tracker

1. В Windows или macOS нажмите **Настройки → Ключ API → Получить ключ**. В Linux откройте раздел ключей прямо в браузере. [Страница ключей Mania Tracker](https://mania-tracker.com/developers#api-keys)
2. Войдите на сайт через свой аккаунт osu! и создайте ключ API. Скопируйте ключ целиком. Он начинается с `mt_`.
3. В Windows или macOS вернитесь в лаунчер и нажмите **Вставить → Сохранить и подключить**. Ключ сохраняется в Диспетчере учётных данных Windows или Связке ключей macOS. Для замены снова откройте **Ключ API**.

На Linux выполните команды в Bash из распакованной папки. Ключ передаётся только этому запуску лаунчера.

```bash
read -rsp 'Ключ Mania Tracker: ' tracker_key
printf '\n'
MANIA_TRACKER_KEY="$tracker_key" ./"Mania Map Analyzer Overlay"
unset tracker_key
```

## 3. Подключите osu!lazer и проверьте карту

1. Полностью закройте osu!lazer, если он уже открыт. В Windows и macOS нажмите **Запустить lazer** в лаунчере. Если приложение попросит указать игру, в Windows выберите `osu!.exe` от lazer, а на Mac укажите папку с `osu!.app`, обычно «Программы».
2. В Linux запустите lazer из отдельного терминала с переменной `OSU_WEBSOCKET_SERVER=1`. Подставьте имя или путь к своему AppImage.

   ```bash
   OSU_WEBSOCKET_SERVER=1 ./osu.AppImage
   ```

3. В osu!lazer переключитесь на режим **osu!mania** и выберите онлайн-карту. Для первой проверки подойдёт известная рейтинговая 4K-карта на 1×. Когда подключение заработает, появятся название карты, MSD, DAN и выбранная скорость. В строке клиента будет указан **osu!lazer**. Теперь можно выбрать скин и включить оверлей, если эта возможность доступна на вашей платформе.

## 4. Настройте показ последнего прохождения по желанию

1. В Windows или macOS нажмите **Настройки → osu! API → Открыть настройки OAuth osu!**. Войдите в свой аккаунт и создайте OAuth-приложение с любым понятным названием. Поле **Callback URL** можно оставить пустым. [Настройки OAuth osu!](https://osu.ppy.sh/home/account/edit#new-oauth-application)
2. Введите в лаунчере **ID пользователя osu!**, **Client ID** и **Client Secret**. ID пользователя — число в адресе профиля вида `osu.ppy.sh/users/123456`. Нажмите **Сохранить и подключить**.
3. Пройдите онлайн-карту. Когда скор появится в недавних результатах osu!, лаунчер оценит прохождение и сохранит результат для этой карты. Для 4K rice без Mirror он пробует восстановить точные тайминги из локального реплея или загружает реплей из osu! API. При отсутствии совпадающих таймингов показывает оценку по джаджментам.

В этой версии диалог настройки **osu! API** доступен в Windows и macOS. В Linux ключ Mania Tracker позволяет смотреть рейтинг выбранной карты.

## Если данные не появляются

| Что показывает лаунчер | Что проверить |
|---|---|
| «Ожидаем osu!lazer» | Полностью закройте игру и снова запустите её через **Запустить lazer** или с `OSU_WEBSOCKET_SERVER=1` на Linux. Убедитесь, что открываете lazer нужной версии. |
| «Mania Tracker отклонил ключ» | Создайте новый ключ на странице Mania Tracker и замените старый. На Linux перезапустите лаунчер с новым значением `MANIA_TRACKER_KEY`. |
| Карта видна, MSD или DAN пустые | Проверьте на другой онлайн-карте osu!mania при 1×. Локальные или изменённые карты, неподдерживаемые моды и скорости без готовой оценки могут не получить рейтинг. |
| Не появился результат прохождения | Проверьте настройку **osu! API** и убедитесь, что прохождение появилось в недавних скорах вашего профиля osu!. |

Оценка карты кэшируется на семь дней отдельно для каждой скорости. Если ошибка повторяется, нажмите **Настройки → Выгрузить журнал** и приложите его к сообщению, указав платформу, карту и скорость. Храните ключи и Client Secret при себе.

## English setup

1. Install **osu!lazer 2026.1115.0 or newer**. On Windows or Linux, select **Settings → Data source → ManiaTracker API**. The launcher restarts automatically and returns to Settings. On macOS, the source is selected automatically. Use the ARM64 ZIP on Apple Silicon. [macOS setup](MACOS.md)
2. On Windows or macOS, select **Settings → API key → Get a key**, sign in with osu!, create a key starting with `mt_`, then select **Paste → Save and connect**. On Linux, open the same page and start the launcher with `MANIA_TRACKER_KEY` using the Bash example above. [Mania Tracker API keys](https://mania-tracker.com/developers#api-keys)
3. Close an already running copy of lazer. Select **Launch lazer** in the launcher, or start the Linux AppImage with `OSU_WEBSOCKET_SERVER=1`. Select an online osu!mania map and confirm the card shows the map title, MSD, and DAN at the selected speed.
4. To enable play ratings on Windows or macOS, select **Settings → osu! API → Open osu! OAuth settings**, create an OAuth application and copy its Client ID and Client Secret into the launcher alongside the numeric osu! user ID from your profile URL. Save the settings, finish a map, and allow time for its submitted score to appear. [osu! OAuth settings](https://osu.ppy.sh/home/account/edit#new-oauth-application)
5. If the launcher cannot see the game, restart lazer with its WebSocket enabled. If the service rejects your key, generate and save a replacement. Use **Settings → Export log** if the issue persists.
