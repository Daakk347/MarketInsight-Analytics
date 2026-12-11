# MarketInsight Analytics

Веб-API для селлеров маркетплейсов: расчёт реальной прибыли с учётом валютных потерь
и построение графика через **внешний сервис визуализации**.

## Архитектура

| Сервис | Проект | Порт (локально) | Назначение |
|--------|--------|-----------------|------------|
| Основной API | WebApplication3 | 7270 | приём данных, расчёт метрик, выдача отчёта |
| Внешний ChartAPI | WebApplication2 | 7271 | рендеринг графика (ScottPlot) |

Основной API агрегирует продажи по месяцам, считает метрики и обращается к ChartAPI
по HTTP за готовым изображением графика.

## Эндпоинты основного API

| Метод | Маршрут | Описание |
|-------|---------|----------|
| POST | `/api/Analytics/calculate` | принимает массив продаж, считает метрики, запрашивает график, возвращает `reportIndex` |
| GET | `/api/Analytics/report/{index}` | HTML-отчёт: метрики, график, помесячная таблица |

## Эндпоинты ChartAPI

| Метод | Маршрут | Описание |
|-------|---------|----------|
| POST | `/api/Chart/generate` | данные → JSON с изображением в Base64 |
| POST | `/api/Chart/generate-image` | данные → изображение напрямую |

## Пример запроса

POST /api/Analytics/calculate
```json
[
  { "month": "2024-01", "productName": "Чехол", "category": "Электроника", "quantity": 100, "salePriceRub": 500, "purchasePriceForeign": 20, "currencyRateAtPurchase": 12.5 },
  { "month": "2024-02", "productName": "Чехол", "category": "Электроника", "quantity": 120, "salePriceRub": 500, "purchasePriceForeign": 20, "currencyRateAtPurchase": 13.0 },
  { "month": "2024-03", "productName": "Чехол", "category": "Электроника", "quantity": 90,  "salePriceRub": 500, "purchasePriceForeign": 20, "currencyRateAtPurchase": 13.5 },
  { "month": "2024-04", "productName": "Чехол", "category": "Электроника", "quantity": 150, "salePriceRub": 500, "purchasePriceForeign": 20, "currencyRateAtPurchase": 14.0 }
]
Логика: выручка = количество × цена продажи; себестоимость = количество × цена закупки × курс;
валютные потери = разница курсов (+15%) × объём закупки; прибыль = выручка − себестоимость − потери.
Стек
ASP.NET Core (.NET 10), ScottPlot, Swagger/OpenAPI, Docker.
Локальный запуск
Открыть решение в Visual Studio, задать несколько запускаемых проектов
(WebApplication2 + WebApplication3), нажать F5.
