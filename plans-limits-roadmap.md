# داکیومنت کارهای معوق — پلن‌ها، سقف‌ها و فعال‌سازی

> وضعیت: **معامله‌نشده**. طبق تصمیم صاحب پروژه، هیچ‌کدوم از این‌ها الان اعمال نمی‌شن.
> وقتی گفته شد «بزن بر اساس داکیومنت»، این سه بخش + تست‌های بلاک‌شده اجرا بشن.

---

## تغییر ۱ — گارد کلید اصلی روی سقف‌های عددی

**فایل:** `backend/src/RooyanEventHandler.Infrastructure/Limits/FeatureLimitService.cs`

**تغییر:** ابتدای `EnsureWithinLimitAsync`:

```csharp
// Master switch OFF = numeric caps are dormant too (single-flip release).
if (!enforcement.EnforcementEnabled)
{
    return;
}
```

**چرا:** الان `EnsureWithinLimitAsync` فقط به `IsEnabled` ردیف پلن نگاه می‌کنه؛ یعنی
SQL فعال‌سازی بدون روشن‌کردن `Plans:EnforcementEnabled` بلافاصله اعمال می‌شه.
بعد از این تغییر: release = روشن کردن یک کلید توی `appsettings`.

**کلید مرتبط:** `Plans:EnforcementEnabled` در:
- `backend/src/RooyanEventHandler.Api/appsettings.json`
- `backend/src/RooyanEventHandler.Worker/appsettings.json`

**تست‌هایی که بعد از این تغییر باید اضافه بشن** (توی `FeatureLimitServiceTests.cs`):
- `LimitsOff` + فیچر فعال با سقف ۱ + مصرف ۹۹۹ → بدون پرتاب
- `LimitsOn` + شرایط مشابه → `PlanLimitExceeded` پرتاب می‌شه
- نکته: تست‌های فعلی با `LimitsOn` نوشته‌شدن؛ پس تغییر روی رفتار فعلی تست‌ها اثری نداره

---

## تغییر ۲ — ساخت سه پلن توی سیدر

**فایل:** `backend/src/RooyanEventHandler.Infrastructure/Persistence/DatabaseSeeder.cs`

### مشخصات پلن‌ها

| Code | Name | Type | BillingPeriodDays | PriceRial |
|---|---|---|---|---|
| `TRIAL` | `Trial` | `PlanType.Trial` | ۱۴ | ۰ |
| `BASIC` | `Basic` | `PlanType.Paid` | ۳۰ | ۰ |
| `PRO` | `Pro` | `PlanType.Paid` | ۳۰ | ۰ |

(قیمت‌ها بعداً توسط صاحب پلتفرم با `PATCH /api/platform/plans/{id}` یا SQL ست می‌شه)

### قواعد

1. `StarterCodes` به `["TRIAL", "BASIC", "PRO"]` تغییر کنه (حذف BUSINESS/ENTERPRISE از لیست استارتر).
2. هر پلن استارترِ **بدون اشتراک**: Name/Type/BillingPeriodDays نرمال بشه + کاتالوگ کامل
   (`FeatureKeys.Catalog` — ۲۰ کلید) با `IsEnabled=false`, `LimitValue=null`.
3. پلن استارترِ **زیر اشتراک**: دست‌نخورده باشه (قاعده فعلی ریپیر).
4. پلن‌های قدیمی `FREE`/`BUSINESS`/`ENTERPRISE`:
   - بدون اشتراک → `IsActive=false` (مخفی می‌شن، رکورد و تاریخشون پابرجاست)
   - زیر اشتراک → دست‌نخورده
5. ساخت پلن فقط برای کدهای ناموجود (`BASIC` روی سرور فعلی ساخته می‌شه؛ TRIAL/PRO از قبل هستن).

**تست‌هایی که بعد از این تغییر باید اضافه بشن** (فایل جدید `DatabaseSeederTests.cs`):
- ساخت سه پلن با مشخصات جدول بالا
- کاتالوگ کامل ۲۰تاییِ خاموش روی هر سه پلن
- ایدمپوتنت: اجرای دوباره سیدر → بدون ردیف تکراری، بدون خطا (ایندکس فیلتردار)
- پلنِ زیر اشتراک: نرمال‌سازی اعمال **نمی‌شه**
- ریپیر: پلنی که قبلاً فیچرش پیش‌فعال شده → به خاموش برمی‌گرده
- پلن‌های قدیمی بدون اشتراک → `IsActive=false`؛ زیر اشتراک → `IsActive=true` می‌مونه
- نکته تستی: `IPasswordHasher` و `ILogger` با stub؛ `IAppDbContext` = `AppDbContext` با InMemory

---

## تغییر ۳ — فعال‌سازی طرح‌ها (روز انتشار)

**ترتیب اجرا:**

1. اعمال تغییر ۱ و ۲ + دیپلوی + اجرای مایگریشن‌ها
2. روشن کردن کلید اصلی توی هر دو `appsettings`:
   ```json
   "Plans": { "EnforcementEnabled": true }
   ```
3. اجرای SQL فعال‌سازی سقف‌ها:

```sql
-- ── TRIAL: ۲ رویداد دوره‌ای + ۵۰ نفر ثبت‌نام دوره‌ای (تصمیم مالک ۲۰۲۶-۱۰) ──
UPDATE "PlanFeatures" SET "IsEnabled" = true, "LimitValue" = 2
WHERE "PlanId" = (SELECT "Id" FROM "Plans" WHERE "Code" = 'TRIAL' AND "DeletedAt" IS NULL)
  AND "FeatureKey" = 'MaxEventsPerPeriod';

UPDATE "PlanFeatures" SET "IsEnabled" = true, "LimitValue" = 50
WHERE "PlanId" = (SELECT "Id" FROM "Plans" WHERE "Code" = 'TRIAL' AND "DeletedAt" IS NULL)
  AND "FeatureKey" = 'MaxTotalParticipants';

-- ── BASIC: ۶ رویداد دوره‌ای + ۱۵۰ نفر ثبت‌نام دوره‌ای ──
UPDATE "PlanFeatures" SET "IsEnabled" = true, "LimitValue" = 6
WHERE "PlanId" = (SELECT "Id" FROM "Plans" WHERE "Code" = 'BASIC' AND "DeletedAt" IS NULL)
  AND "FeatureKey" = 'MaxEventsPerPeriod';

UPDATE "PlanFeatures" SET "IsEnabled" = true, "LimitValue" = 150
WHERE "PlanId" = (SELECT "Id" FROM "Plans" WHERE "Code" = 'BASIC' AND "DeletedAt" IS NULL)
  AND "FeatureKey" = 'MaxTotalParticipants';

-- ── PRO: ۱۴ رویداد دوره‌ای + ۳۵۰ نفر ثبت‌نام دورهای ──
UPDATE "PlanFeatures" SET "IsEnabled" = true, "LimitValue" = 14
WHERE "PlanId" = (SELECT "Id" FROM "Plans" WHERE "Code" = 'PRO' AND "DeletedAt" IS NULL)
  AND "FeatureKey" = 'MaxEventsPerPeriod';

UPDATE "PlanFeatures" SET "IsEnabled" = true, "LimitValue" = 350
WHERE "PlanId" = (SELECT "Id" FROM "Plans" WHERE "Code" = 'PRO' AND "DeletedAt" IS NULL)
  AND "FeatureKey" = 'MaxTotalParticipants';

-- ── UNLIM: هیچ فیچری فعال نمی‌شه (سقف خودش صفره) ──
```

**راستی‌آزمایی:**

```sql
SELECT p."Code", f."FeatureKey", f."IsEnabled", f."LimitValue"
FROM "PlanFeatures" f JOIN "Plans" p ON p."Id" = f."PlanId"
WHERE f."DeletedAt" IS NULL
  AND f."FeatureKey" IN ('MaxEventsPerPeriod', 'MaxTotalParticipants')
ORDER BY p."Code";
-- انتظار: TRIAL 2/50 ، BASIC 6/150 ، PRO 14/350 ، UNLIM ردیف‌ها هست ولی IsEnabled=false
```

**تذکر از فیچر اضافه‌بار (کاهش/افزایش اشتراک مالک):**
- کاهش اضافه‌ها فقط تا صفر می‌ره (`ExtraDays/ExtraEvents/ExtraParticipants`)؛ سقف پایه‌ی پلن با کاهش دست مالک کم می‌شه.
- `EffectiveLimit = LimitValue + Extra*` فقط برای دو کلید دوره‌ای `MaxEventsPerPeriod` و `MaxTotalParticipants`.

**Rollback (در صورت نیاز):**

```sql
UPDATE "PlanFeatures" SET "IsEnabled" = false, "LimitValue" = null
WHERE "FeatureKey" IN ('MaxEventsPerPeriod', 'MaxTotalParticipants');
-- + برگردوندن "Plans": { "EnforcementEnabled": false } توی هر دو appsettings
```

**تست‌هایی که بعد از فعال‌سازی قابل نوشتنن** (نیازمند تغییر ۱):
- سرتاسری: پلن واقعیِ سیدشده (مثل TRIAL با سقف ۲/۵۰) + اشتراک → سومین رویداد و پنجاه‌ویکمین نفر رد می‌شن
- مرز دقیق: رویداد دوم و نفر پنجاهم آزادن
- + extras: با `ExtraEvents=1` سومین رویداد روی TRIAL آزاد می‌شه

---

## وضعیت تست‌ها (آپدیت ۲۰۲۶-۱۰) — تغییرات ۱ و ۲ زده شده، تست‌ها سبز

تغییرات ۱ و ۲ + extras (ExtraDays/ExtraEvents/ExtraParticipants) اعمال شدن، و این تست‌ها نوشته و همه ۱۲۲ تست سبزن:

| دسته | فایل | وضعیت |
|---|---|---|
| سیدر: پلن‌های استاندارد/قیمت‌ها/UNLIM/legacy | `DatabaseSeederTests.cs` (۶ تست) | ✅ نوشته و سبز |
| گارد کلید اصلی خاموش/روشن + extras | `ExtrasAndGatesTests.cs` (۸ تست) | ✅ نوشته و سبز |
| تمدید (ریست extras، فعال‌سازی مجدد، بازه پلن) | `RenewalLifecycleTests.cs` (۳ تست) | ✅ نوشته و سبز |
| افزایش/کاهش اشتراک (شیفت EndsAt، clamp صفر) | `SubscriptionQuotaTests.cs` (۴ تست) | ✅ نوشته و سبز |
| رسید بعد از انقضا (Approve رد می‌شه) | `PaymentReviewGateTests.cs` (۱ تست) | ✅ نوشته و سبز |
| سرتاسری پلن سیدشده TRIAL/BASIC (۳ تست) | — | ⏳ فقط بعد از تغییر ۳ (فعال‌سازی در روز استقرار) |

## تست‌هایی که **الان** (بدون هیچ تغییر کدی) نوشته می‌شن

توی `backend/tests/RooyanEventHandler.Application.Tests/`:

1. **`PeriodQuotaTests.cs` (جدید):**
   - `MaxEventsPerPeriod=2` → سومین رویداد `PlanLimitExceeded`؛ دومی آزاد (مرز)
   - رویداد **حذف‌شده** (soft-delete) در شمارش دوره‌ای لحاظ **نمی‌شه**
   - رویدادهای دوره قبل با **تمدید** (`CreateSubscriptionHandler`) ریست می‌شن
   - `MaxTotalParticipants=20` → ۲۱ نفر رد؛ **همراه‌ها جدا** شمرده می‌شن
   - فقط ثبت‌نام‌های `Confirmed` حساب می‌شن (رسید ارسال‌شده/در انتظار نه)
   - `MaxParticipantsPerEvent` سقف تک‌رویداد
   - `MaxParticipantsPerRegistration` سقف همراه هر ثبت‌نام
2. **افزوده‌های `FeatureLimitServiceTests.cs`:**
   - پوشش مستقیم `GetCurrentPeriodStartAsync` با چند اشتراک فعال (ماجورترین `EndsAt`)
