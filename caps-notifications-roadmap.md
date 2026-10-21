# رودمپ فاز بعد — سقف‌های مستقل + کلید ثبت‌نام پس از انقضا + اعلان سقف + منوی اشتراک

> تاریخ: 2026-10-19 | زبان: فارسی | ریپو: github.com/EhsanRP/rooyan.git (main)
> رودمپ قبلی: `roadmap-owner-access-tests.md` (F1–F5 + سوییت‌های A/B/C/D — کومیت‌های a559bf9، 56c8518؛ سبز).
> کاربر SSH ندارد؛ دستورهای سرور را خودش اجرا و خروجی را می‌چسباند.

---

## 0) خواسته‌های کاربر (این فاز) — G1 تا G4

1. **G1 — استقلال سقف‌ها:** رسیدن به هر سقف (مثلاً حداکثر رویداد) نباید پلن را غیرفعال کند و نباید ثبت‌نام را قطع کند — فقط «همان اقدام همان سقف» رد شود. ✅ بررسی کد: **رفتار فعلی همین است** (`FeatureLimitService.EnsureWithinLimitAsync` هر کلید را مستقل چک می‌کند و فقط `BusinessRuleException` همان کلید را می‌اندازد)؛ باید با تست قفل شود.
2. **G2 — کلید «امکان ثبت‌نام پس از انقضا»** در تنظیمات ربات اونر:
   - روشن = رفتار فعلی: ثبت‌نام رویدادهای در جریان حتی پس از انقضای اشتراک ادامه دارد.
   - خاموش = پس از انقضای اشتراک، ثبت‌نام بسته شود (کد مسدودی جدید → پیام فارسی).
   - **تصمیم کاربر: مقدار پیش‌فرض = خاموش (blocked)** — یعنی بعد از آپدیتِ این فاز، ثبت‌نامِ پس از انقضای کامل اشتراک به‌صورت پیش‌فرض بسته است و اونر باید از تنظیمات پلتفرم روشنش کند. (رفتار فعلی سیستم عوض می‌شود؛ کاربر به‌طور صریح این را خواسته است.)
   - **تصمیم کاربر: فقط انقضای کامل** — دورهٔ لطف (GracePeriod) همیشه باز بماند؛ کلید فقط روی `ExpiredOrNone` اثر دارد.
   - ⚠️ نام دقیق دکمه مطابق درخواست کاربر: «🔓 امکان ثبت‌نام پس از انقضا» (معنای درست «انقضای اشتراک» است — در پیام دکمه فقط «پس از انقضا» می‌نویسیم).
   - این کلید باید **مستقل از `Plans:EnforcementEnabled`** کار کند (کلید آن پلتفرم، نه خاموشی Change 3، نباید این کلید را بی‌اثر کند).
3. **G3 — اعلان لحظهٔ رسیدن به هر ماکسیمم به ادمین‌های مجموعه:**
   - ربات ادمین به همهٔ ادمین‌های فعال پیام بدهد:
     - رویداد: «⚠️ شما سقف رویدادهای پلن خود را استفاده کردید.»
     - ثبت‌نامی: «⚠️ شما سقف ثبت‌نامی‌های پلن خود را استفاده کردید.»
   - فقط در لحظهٔ «همین الان رسید» (usage == cap نه usage > cap) تا اسپم نشود.
   - **تصمیم کاربر: حتی وقتی `Plans:EnforcementEnabled=false` است هم اعلان بفرست** (اطلاع‌رسانی مستقل از اجرای سقف).
4. **G4 — منوی «اشتراک» در تنظیمات ربات ادمین:** تاریخ انقضا + رویدادهای برگزارشده و باقی‌مانده + ثبت‌نامی‌های استفاده‌شده و باقی‌مانده.
5. **G5 (تصمیم کاربر) — اعلان به اونرها در ربات اونر:** وقتی مجموعه‌ای به هر سقف رسید، به همهٔ اونرهای **فعال** در ربات اونر هم پیام برود:
   - قالب: «⚠️ مجموعه «{tenantName}» سقف {capTitle} پلن خود را استفاده کردید.»
   - ارسال از طریق توکنِ بات ادمینِ همان مجموعه به `TelegramUserId` هر `PlatformOwner` فعال (`TenantTelegramSender` — بدون زیرساخت جدید؛ پیام از حساب بات ادمینِ مجموعه به چت اونر می‌رسد).

## 0-ب) الزامات کیفیت تست کاربر — فازها بدون تست سبز قابل تحویل نیستند
برای **همهٔ** موارد G1–G5:
- **تست رفتاری کامل** (Suite F): روند درست رفت و برگشت، دکمه‌ها کار کنند، پیام‌ها درست لود و رندر شوند.
- **فرمت و شکلِ متنِ خروجی** assertion دقیق شود — نه فقط "شامل همان string است": هر دو بات کیبورد و متن‌ها تکی داکی؛ فرمت‌های {0}…، تاریخی/عددی (N0)، یونیکد — روی همه assert دقیق.
- لود شدن پیام‌ها (BotStrings انگلیسی/فارسی seeding، قالب‌های اعلان)، جدول کارکردهای مستقل در `OwnerMenuSuite`/`MyEventsSuite` هم گسترش یابد.

---

## 1) یافته‌های کد (پیش‌فرض‌های پیاده‌سازی)

- `FeatureLimitService` (`backend\src\RooyanEventHandler.Infrastructure\Limits\FeatureLimitService.cs`):
  - `EnsureWithinLimitAsync(botId, key, usage)` — مستقل در هر کلید (خط 47–70). `FeatureLimit(IsEnabled, LimitValue)`.
  - اکستراها (ادیتِ اونر): `MaxEventsPerPeriod → ExtraEvents`، `MaxTotalParticipants → ExtraParticipants` (خط 28–41).
  - `GetSubscriptionAccessAsync` → Active / GracePeriod / ExpiredOrNone (خط 89–115)؛ tenantِ بدون اشتراک = Active.
  - `EnsureRegistrationAllowedAsync` (خط 222–239): فعلاً فقط `BotDeactivated` را می‌بندد — **جای گیر G2 همین‌جاست.**
  - `EnsureCanCreateEventAsync` (خط 118–133): رویداد جدید در GracePeriod را می‌بندد (`SubscriptionGracePeriod`)؛ ثبت‌نامِ در جریان را بند نمی‌داند.
  - همین ۴ دست، از `enforcement.EnforcementEnabled=false` زود خارج می‌شوند (خط 51/121/139/154/226).
- کلیدهای سقف (`FeatureKeys.cs`): `MaxTotalEvents`, `MaxActiveEvents`, `MaxEventsPerPeriod`, `MaxTotalParticipants`, `MaxParticipantsPerRegistration`, `MaxParticipantsPerEvent`, `MaxActiveDiscounts`, `MaxPaymentMethods`, `MaxAdmins`.
- نقاط مصرف محصولات: `CreateEvent.cs` (107–120: MaxTotalEvents، MaxEventsPerPeriod، MaxActiveEvents)، `StartRegistration.cs` (95: PerRegistration، 102–109: TotalParticipants فقط وقتی periodStart≠null، 111–125: PerEvent با شمارش Confirmed).
- نکته ظریف: `MaxTotalParticipants` فقط وقتی چک می‌شود که اشتراکِ در بازه وجود داشته باشد (`periodStart is not null`)؛ سایت بدون اشتراک سقف دوره ندارد.
- پیام‌های مشتری mapping: `UpdateDispatcher.cs:467` — `"PlanLimitExceeded" => S("err_plan_limit")`.
- notify infra موجود: `TenantTelegramSender` + قالب‌های `backend\src\RooyanEventHandler.Infrastructure\Resources\Messages\fa\*.json` (الگوی PaymentRejected؛ B10).
- سرویس اونر BotGroups: `PeriodEventsHeld` / `PeriodConfirmedParticipants` قبلاً محاسبه می‌شوند (BotGroups.cs:140–141) — الگوی شمارش برای G4 قابل استفاده مجدد.
- callbackهای اونر (فعلی): `set, ow, owa, owt:{tg}:{0|1}, owc:{key}` … (همه ≤64 بایت).
- تست‌های موجود: بک‌اند 133، اونر 13، ادمین 5، مشتری 23 — همه سبز. تست‌های عمداً متمرکز: `PlansTests.cs` (بک‌اند؛ quota/limit)، `AdminMenuTests.cs` (ادمین؛ اشتراک + اعلان) — پسوند سوییت‌های قبلی.

---

## 2) پیاده‌سازی — گام‌به‌گام

### G1 — قفل‌کردن استقلال سقف‌ها (فقط تست + یک اصلاح ظریف)
- تست بک‌اند: با پلنِ فعال با `MaxActiveEvents=2` و `MaxTotalParticipants=10`:
  - ساختن رویداد سوم → `PlanLimitExceeded` روی MaxActiveEvents؛
  - ثبت‌نام تا سقف ۱۰ نفر **همچنان می‌گذرد** (بدون هیچ بسته‌شدن عمومی)؛
  - به‌دنبال رسیدن به سقف رویداد: هیچ تغییری در Status پلن/اشتراک/بات رخ نمی‌دهد (`Subscription.Status` همچنان Active)؛
  - `write-status` probe همچنان null (بات نوشتنی می‌ماند).
- اگر یافت شد مسیری وضعیت اشتراک را به‌خاطر سقف تغییر می‌دهد → حذف/جداسازی (طبق بررسی فعلی: وجود ندارد؛ صرفاً تست قفل).

### G2 — کلید پلتفرمی «ثبت‌نام پس از انقضا»
- **ذخیره‌گاه:** موجودیت جدید `PlatformSetting` (`Domain\Entities\PlatformSetting.cs`: `Id, Key, Value, CreatedAt/UpdatedAt` — BaseEntity؛ DbSet در `AppDbContext` + پیکربندی)؛ کلید: `Registrations.AfterExpiry` با مقدار `"allowed"|"blocked"`؛ **seed پیش‌فرض `blocked` (تصمیم کاربر — سوال ۳)**: بعد از دیپلوی این فاز، ثبت‌نامِ پس از انقضای کامل اشتراک به‌صورت پیش‌فرض بسته است و اونر باید از تنظیمات روشنش کند.
- **مایگریشن:** `dotnet ef migrations add AddPlatformSetting` از `backend\src\RooyanEventHandler.Api` (با `ASPNETCORE_ENVIRONMENT=Production` روی سرور، یا لوکال و کریر فایل).
- **API:**
  - `GET /api/platform/settings/registrations-after-expiry` → `PlatformSettingDto(string Value)` (PlatformScope) — برای اونر-بات.
  - `PUT` همان مسیر با ریکوئست `SetPlatformSettingRequest(string Value)` — اعتبارسنجی مقدار، Audit.
  - فایل فیچر جدید: `backend\src\RooyanEventHandler.Application\Features\Platform\PlatformSettings.cs` (کوئری + فرمان).
  - `PlatformSettingsController` در `PlatformControllers.cs`.
- **منطق بسته‌شدن** در `FeatureLimitService.EnsureRegistrationAllowedAsync`:
  - اول چک `BotDeactivated` (بدون تغییر)؛ سپس:
    - `access == ExpiredOrNone` و toggle=«blocked» (پیش‌فرض) → `BusinessRuleException("RegistrationPostExpiryBlocked", ...)`
    - **تصمیم کاربر (سوال ۱): فقط انقضای کامل (`ExpiredOrNone`)** — `GracePeriod` همیشه باز بماند (کاربر در دورهٔ لطف پول داده و حق دارد ثبت‌نام کند).
  - **این چک بیرونِ گیت `EnforcementEnabled=false` اجرا شود** (خواستهٔ G2: مستقل از Change 3).
- **کلاینت‌بات:** mapping کد جدید در `UpdateDispatcher.cs` (کنار 467) → کلید جدید `err_reg_after_expiry`: «⛔️ ثبت‌نام پس از انقضای اشتراک مجموعه بسته شده است.»
- **اونر-بات:** زیرمنوی `⚙️ تنظیمات`:
  - در منو کنار «👥 ادمین‌های اونر»، ردیف جدید: «🔓 امکان ثبت‌نام پس از انقضا (فعال)» / «🔒 … (غیرفعال)» — callback `ox` (نمایش وضعیت) و `ox:{0|1}` (تاگل).
  - UI استاندارد: edit-in-place + پیام تأیید «ثبت‌نام پس از انقضا: ✅ روشن شد / ⚫️ خاموش شد» + بازگشت.

### G3 — اعلان لحظهٔ برخورد به سقف، به ادمین‌های مجموعه
- ** محل:** هتلرهای مدیریت‌پذیر، بعد از موفقیتِ اقدام‌ساز، با helper جدید `NotifyCapReachedAsync(botInstanceId, featureKey, usage)`:
  - پس از `CreateEvent` (ساخت موفق رویداد) برای MaxActiveEvents / MaxEventsPerPeriod / MaxTotalEvents.
  - پس از **تأیید ثبت‌نام** (`ConfirmRegistration`) برای `MaxTotalParticipants` (مصرفِ Confirmed همان‌جا بالا می‌رود) و `MaxParticipantsPerEvent`.
  - دلیل: ثبت‌نام ساخته‌شده هنوز Unpaid است و ممکن است رد شود؛ اعلان «رسیدم به سقف» را روی Chain حساب زمانی که واقعاً Confirmed می‌شود می‌فرستیم.
- **قالب** جدید `Infrastructure\Resources\Messages\fa\PlanLimitReached.json`:
  - `{capTitle}` → «رویداد» برای MaxActiveEvents/MaxEventsPerPeriod/MaxTotalEvents و «ثبت‌نامی» برای MaxTotalParticipants/MaxParticipantsPerEvent.
  - متن: «⚠️ شما سقف `{capTitle}`های پلن خود را استفاده کردید. برای ادامه پلن را ارتقا/تمدید دهید.»
- **دریافت‌کنندگان:** همهٔ `TenantAdmins` فعال (بر اساس `TenantTelegramSender` — الگوی `PaymentReview` در `ConfirmRegistration`) + اونرهای فعال (G5 پایین).
- **تصمیم کاربر (سوال ۲): اعلان حتی وقتی `Plans:EnforcementEnabled=false` است هم ارسال شود** — گاردهای `usage == cap && IsEnabled` فقط روی وضعیت خود ردیفِ سقف چک شود، نه روی کلید کلی Change 3.
- **G5 — اعلان به اونرها (تصمیم کاربر، سوال ۴):** همان helper، هم‌زمان به همهٔ `PlatformOwner` فعال (rows با `IsActive=true`):
  - قالب دوم `Infrastructure\Resources\Messages\fa\OwnerCapReached.json`: «⚠️ مجموعه «{TenantName}» سقف {CapTitle}های پلن خود را استفاده کرد.» (TenantName = نام/یوزرنیم باتِ ادمینِ مجموعه).
  - ارسال با همان `TenantTelegramSender` (توکن بات ادمینِ مجموعه → چتِ شخصی هر اونر فعال)؛ اگر باتِ مجموعه Deactivated است، تلاش برای اونر skip شود (خطا نباید مسیر اصلی را بشکند — try/catch per recipient مثل الگوی موجود).
  - ربات اونر هیچ کد جدیدی برای دریافت لازم ندارد (پیام TG مستقیم است؛ polling/webhook اونر فقط آپدیت‌های خودش را می‌گیرد).

### G4 — منوی «اشتراک» در تنظیمات ربات ادمین
- **API جدید:** `GET /api/limits/subscription` (BotScope) — فیچر جدید `backend\src\RooyanEventHandler.Application\Features\Limit\TenantSubscriptionView.cs`:
  - `TenantSubscriptionDto( string PlanName, string PlanCode, string Status /* فعال/لطف/منقضی */, DateTimeOffset? EndsAt, DateTimeOffset? GraceEndsAt, long EventsHeldThisPeriod, long? MaxEventsThisPeriod /* cap + ExtraEvents، null=سقف فعال نیست */, long ActiveEvents, long? MaxActiveEvents /*cap*/، long TotalEvents, long? MaxTotalEvents /*cap*/، long ParticipantsUsedThisPeriod, long? MaxParticipantsThisPeriod /* cap + ExtraParticipants، null=سقف فعال نیست */ )`.
  - زوج‌های «استفاده/سقف/باقی‌مانده» را با قاعدهٔ والد خود (`PeriodEventsHeld` الگوی BotGroups) محاسبه کن؛ «باقی‌مانده» اگر سقف فعال نیست = `null` (نمایش «نامحدود»).
- **ادمین-بات:** زیرمنوی `⚙️ تنظیمات` → ردیف «💳 اشتراک» → callback `sub:view`؛ پیام تک با کارد تقییمی:
  «💳 اشتراک: 👑 {plan} — 🟢 فعال
   📅 پایان: {date} (گرس: …)
   📆 رویدادهای دوره: {used}/{max} (باقی‌مانده: …)
   👥 ثبت‌نامیِ دوره: {used}/{max} (باقی‌مانده: …)»
  + دکمه «◀️ بازگشت» به تنظیمات.

### ردیف‌بندی UI استاندارد (یادآوری)
- اونر: mixed UI (کیبورد پایین + inline edit-in-place + بازگشت در همه مراحل + fallback delete+send).
- ادمین: پیام کارد تکی + دکمهٔ بازگشتعنوان؛ تغیر وضعیت از کاکتیب اتصال (بدون ری‌حین).

---

## 3) ردیف تست‌های فاز (سوییت F — همپوش با سوییت‌های قبلی)

### بک‌اند (پیکربندی، در `PlansTests.cs` / فایل جدید `CapsAndGateTests.cs`)
- **F1 استقلال:** MaxActiveEvents پر → ثبت‌نام تا سقف نفرات آزاد؛ بدون تغییر Status اشتراک/بات.
- **F4 پلن‌view:** مقادیر `TenantSubscriptionDto` در سه حالت (Active / Grace / Expired)، با اکستراها (ExtraEvents/ExtraParticipants) و `null=نامحدود`.
- **F2 gate:** پیش‌فرض DB = **blocked (تصمیم ۳)**؛ blocked → ثبت‌نام پس از انقضای کامل بسته (کد `RegistrationPostExpiryBlocked`)؛ allowed → گذرد؛ **GracePeriod همیشه باز (تصمیم ۱)** — تست GracePeriod در هر دو حالت کلید؛ بدون اشتراک اصلاً (access=Active) → همیشه آزاد؛ بات Deactivated → همیشه بسته (مستقل از کلید).
- **F3 اعلان (ادمین + اونر/G5):** رسیدن دقیق به سقف → یک پیام «سقف ثبت‌نامی» به همهٔ ادمین‌های فعال + یک پیام «مجموعه X سقف…» به هر اونر فعال؛ گارد usage==cap → تلاش بعدی (که مسدود می‌شود) اعلان دوباره نمی‌فرستد؛ وقتی EnforcementEnabled=false اعلان‌ها همچنان می‌آیند (تصمیم ۲)؛ الگوی متن‌ها assertion دقیق (شکل جمله + {CapTitle}+"ها").

### اونر-بات (تست‌های حالتی به `OwnerMenuSuite.cs`)
- منوی تنظیمات `ox` وضعیت را درست نشان می‌دهد (**پیش‌فرض خاموش/بسته — تصمیم ۳**)؛ تاگل `ox:0/1` → PUT + کارد تأیید («🔓 فعال شد» / «🔒 غیرفعال شد») + بازگشت؛ همهٔ callbackها ≤64 بایت؛ تست رفتاری رفت‌وبرگشت (بازگشت از sub-menu به تنظیمات و به main).

### ادمین-بات (به `AdminPaymentFlowTests.cs` + فایل جدید `AdminSubscriptionTests.cs`)
- منوی تنظیمات گزینهٔ «💳 اشتراک» و view کارد با format درست (تاریخ، استفاده/سقف/باقی‌مانده، «نامحدود» وقتی سقف null) — assertion دقیق روی هر خط + دکمهٔ بازگشت به تنظیمات.
- اعلان سقف: رسیدن به سقف در مسیر `ConfirmRegistration` → پیام «سقف ثبت‌نامی»؛ در `CreateEvent` → پیام «سقف رویداد»؛ متن‌ها با قالب JSON مقایسهٔ دقیق شوند.

### مشتری-بات (به `MyEventsSuite.cs`)
- mapping `RegistrationPostExpiryBlocked` → `err_reg_after_expiry`؛ assert دقیق متن + mapping قبلی `PlanLimitExceeded` دست‌نخورده بماند.

### الزامات فرمت/لود پیام (تصمیم کاربر — برای همهٔ آیتم‌ها الزامی)
- **لود ریسورس‌ها:** تستِ راه‌اندازی هر بات: همهٔ کلیدهای مصرف‌شدهٔ `BotStrings` resolve شوند (کلید گم‌شده = fail)؛ هر دو قالب جدید (`PlanLimitReached.json`, `OwnerCapReached.json`) لود و جای‌گذاری placeholderها صحیح شود.
- **شکل متن (دقیق، نه substring):** رویداد → «⚠️ شما سقف رویدادهای پلن خود را استفاده کردید.» / ثبت‌نامی → «⚠️ شما سقف ثبت‌نامی‌های پلن خود را استفاده کردید.» / اونر → «⚠️ مجموعه «{TenantName}» سقف {CapTitle}های پلن خود را استفاده کرد.» — مساوی با رشتهٔ سورس از قالب JSON (نه hardcode دوگانه در تست؛ تست از همان loader می‌خواند).
- **دکمه‌ها/روندها:** هر دکمهٔ جدید (💳 اشتراک در ادمین؛ 🔓/🔒 toggle در اونر) callback درست تولید کند؛ مسیر کامل: منو → sub-menu → بازگشت → main؛ edit-in-place + fallback delete+send در خطا (الگوی موجود).

---

## 4) فایل‌های هدف (تفکیک و ویرایش)

- بک‌اند:
  - `backend\src\RooyanEventHandler.Infrastructure\Limits\FeatureLimitService.cs` — `EnsureRegistrationAllowedAsync` (G2) + helper اعلان `NotifyCapReachedAsync` (G3/G5؛ یا contract جدید در `IFeatureLimitService.cs`).
  - `backend\src\RooyanEventHandler.Application\Features\Events\CreateEvent.cs` + `ConfirmRegistration.cs` — هوکِ اعلان بعد از موفقیت.
  - `backend\src\RooyanEventHandler.Application\Features\Platform\PlatformSettings.cs` (جدید) — GET/PUT تنظیم.
  - `backend\src\RooyanEventHandler.Application\Features\Limit\TenantSubscriptionView.cs` (جدید) + `Contracts\Platform.cs` (DTO).
  - `backend\src\RooyanEventHandler.Api\Controllers\PlatformControllers.cs` (settings) + `BotControllers.cs` یا `LimitController` (limits/subscription).
  - `backend\src\RooyanEventHandler.Domain\Entities\PlatformSetting.cs` (جدید) + `AppDbContext` + مایگریشن.
  - `Resources\Messages\fa\PlanLimitReached.json` (جدید) + `OwnerCapReached.json` (جدید، برای اونرها — G5).
  - سیدر: default `PlatformSetting(Registrations.AfterExpiry="blocked")` به‌صورت create-if-missing BEFORE existing tenants (تصمیم ۳).
- اونر-بات: `owner-bot\src\RooyanEventHandler.ServiceOwnerBot\Program.cs` — router `ox` + UI.
- ادمین-بات: `client-bot-admin\src\RooyanEventHandler.Bot.Admin\UpdateHandlers\AdminDispatcher.Settings.cs` (یا هم‌نام فایل تنظیمات) — منوی اشتراک.
- مشتری-بات: `client-bot\src\RooyanEventHandler.Bot\UpdateHandlers\UpdateDispatcher.cs:467` — mapping + `Resources\BotStrings.fa.json` کلید `err_reg_after_expiry`.
- تست‌های جدید در همان پوشه/پروژهٔ سوییت‌های قبلی (بک‌اند tests، اونر tests، ادمین tests، مشتری tests).

## 5) سرور/دیپلوی
- مایگریشن جدید: پس از republish بک‌اند، `ASPNETCORE_ENVIRONMENT=Production dotnet ef database update` (اسکریپت کاربر انجام می‌دهد).
- republish بک‌اند API + Worker + هر سه ربات (کومیت پوش‌شده بعدی).

## 6) سوالات باز — همه پاسخ داده شد (کاربر، 2026-10-19)
1. دورهٔ لطف: ❌ بسته نشود؛ کلید فقط روی انقضای کامل (`ExpiredOrNone`) — تصریح شد.
2. اعلان وقتی EnforcementEnabled=false: ✅ بله، بفرست.
3. پیش‌فرض کلید G2: **خاموش (blocked)**.
4. اعلان به اونرها: ✅ در ربات اونر رسید پیام «فلان مجموعه، فلان سقف را استفاده کرد» → G5.

## 7) وضعیت فعلی — پیاده‌سازی کامل شد (2026-10-22)

### اجرا شده
- **G1** — تست‌های قفل استقلال سقف‌ها در `CapsAndGateTests.cs`: سقف پر شده هیچ سقف دیگری را نمی‌بندد؛ write-probe خالی می‌ماند؛ وضعیت اشتراک Active می‌ماند.
- **G2** — entity `PlatformSetting` + مایگریشن `20261020190856_AddPlatformSetting` + seeder «ایجاد اگر نبود» (`Registrations.AfterExpiry=blocked`) + API `GET/PUT api/platform/settings/registrations-after-expiry` (PlatformScope) + گیت `EnsureRegistrationAfterExpiryAsync` در `FeatureLimitService.EnsureRegistrationAllowedAsync` (دورهٔ لطف همیشه باز؛ `BotDeactivated` همیشه بسته؛ مستقل از `Plans:EnforcementEnabled`) + متن اختصاصی کلاینت‌بات (`err_reg_after_expiry`) + ردیف تنظیمات اونر-بات («ox» / تاگل «oxt:{0|1}»).
- **G3** — `ICapReachedNotifier` (Application) + `CapReachedNotifier` (Infrastructure): دقیقاً روی `usage == cap`؛ دو ردیف `Notification` (`PlanLimitReached` با scope `AllAdmins` + `OwnerCapReached` با scope `PlatformOwners` جدید)؛ هوک در `CreateEventHandler` و مسیر approve در `PaymentReview` (سقف‌های سرگروه/دوره/کل رویداد روی شناسهٔ ربات ادمینِ مجموعه)؛ اعلان‌ها با `EnforcementEnabled=false` هم می‌روند (تصمیم ۲)؛ CapTitle: «رویداد» / «ثبت‌نامی».
- **G4** — `TenantSubscriptionDto` + `GetTenantSubscriptionQuery/Handler` + `GET api/limits/subscription` + کارت «💳 اشتراک» در تنظیمات ادمین-بات (status: فعال/لطف/منقضی/بدون اشتراک؛ extras از ستون‌های `ExtraEvents`/`ExtraParticipants`؛ سقف null → «نامحدود»؛ اشتراک منقضی سقف‌ها را null نشان می‌دهد).
- **G5** — `RecipientScopeType.PlatformOwners=4` + فن‌اوت مالکان پلتفرم در `NotificationDeliveryWorker.ResolveRecipientsAsync` از طریق توکن ربات ادمینِ همان مجموعه.
- **دریافت لیست اعضا (خواستهٔ جدید)** — دکمهٔ «📋 دریافت لیست اعضا» دقیقاً بالای ردیف «ویرایش» در منوی مدیریت رویداد؛ فقط ثبت‌نام‌های `Confirmed`؛ قالب ۲ خطی (نام+«(سرگروه)» / تلفن)؛ chunking زیر سقف ۴۰۹۶ با بودجهٔ ۳۵۰۰ کاراکتر.
- **QR (خواستهٔ جدید)** — هنگام ساخت رویداد و هنگام «دریافت لینک رویداد»: عکس PNG از لینک عمیق با **لینک به‌عنوان caption**؛ خطای QR غیرکشنده است (`QRCoder 1.6.0`).

### نتیجهٔ تست‌ها (2026-10-22) — همه سبز
| سوییت | قبل | بعد |
|---|---|---|
| backend Application | 121 | **146** |
| backend Domain | 11 | 11 |
| backend Integration | 1 | 1 |
| owner-bot | 13 | **18** |
| admin-bot | 5 | **12** |
| client-bot | 23 | **29** |

مجموع: **217 سبز / 0 قرمز**.

### باگ‌های اصلاح‌شده در حین تست‌ها
- chunking لیست اعضا: بلوک‌های بعدی اعضا هرگز به متن پیام اضافه نمی‌شدند (تست regression با ۱۲۰ عضو اضافه شد).
- سینتکس object-initializer در منوی G2 اونر-بات (`new[]` شد).
- callbackهای جدید `ox` / `oxt:1` / `evmembers:{n}` / `sub:view` در حلقهٔ تک‌بایتی-۶۴ گنجانده شدند.

### دیپلوی
1. `dotnet ef database update` (مایگریشن `AddPlatformSetting`)؛ seeder ردیف پیش‌فرض `blocked` را می‌سازد.
2. رهاکردن سوییچ `Plans:EnforcementEnabled` همچنان آزاد است — اعلان‌های سقف بدون آن هم کار می‌کنند.

### موکول شد (آگاهانه)
- باگ تأخیر تحویل اعلان (رسید تأییدشده ولی پیامی ارسال نشده) → فاز بعدی؛ منطق retry این فاز دست نخورد.
- همهٔ تغییرات فعلاً **uncommitted** است؛ دسته‌بندی کومیت + push و فرمان‌های دیپلوی نهایی برای کاربر باقی مانده است.
