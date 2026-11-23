# Publishing Spaceful on the Microsoft Store — step by step

Plan on about 1–2 hours of your time, then up to 3 business days for Microsoft's review.
You'll need: your Microsoft account, an ID document (for identity verification), and bank/tax details (to be paid for Premium sales).

Throughout, **"run"** means: open **PowerShell** (Start menu → type `PowerShell` → Enter), then paste the command.
First go to the project folder:
```
cd "$env:USERPROFILE\Documents\Spaceful"
```

---

## Part A — Create your developer account (one time, ~15 minutes)

1. Go to **https://storedeveloper.microsoft.com** and choose **Get started** (or **Sign up**).
2. Sign in with your personal Microsoft account.
3. Choose **Individual** (free for individuals in most countries; if a fee is shown, you're on the old sign-up path or in a country where the fee still applies).
4. Enter your name, address and contact email. Your **publisher display name** is what customers see as the developer — choose it carefully (e.g. your name or a studio name). It cannot be "Microsoft" or anyone else's brand.
5. Complete identity verification (photo of ID + selfie). This can take from minutes to a couple of days.
6. When it's done you land in **Partner Center** (https://partner.microsoft.com/dashboard).

## Part B — Reserve the name "Spaceful" (~2 minutes)

1. Partner Center → **Apps and games** → **+ New product** → **MSIX or PWA app**.
2. Type **Spaceful** → **Check availability** → **Reserve product name**.
   - If it's taken, try "Spaceful – Storage & Organiser", or tell Claude to rename.

## Part C — Create the Premium add-on (~10 minutes)

1. In your new app's page → **Add-ons** (left menu) → **Create a new add-on**.
2. **Product type: Durable.** (Never choose "Subscription".)
3. **Product ID:** `spaceful.premium.lifetime` (exactly this — the app also recognises it).
4. **Create**. You now see the add-on's **Store ID** at the top (12 characters, starts with **9**, e.g. `9NABCDEFGHIJ`). Copy it somewhere.
5. Fill in the add-on's sections:
   - **Properties** → Product lifetime: **Forever**. Content type: **Electronic software download** (or the closest option offered). Save.
   - **Pricing and availability** → Base price: **5.99 USD** (Partner Center converts to every currency). Markets: all. Visibility: available for purchase. Save.
     - Alternative: base price 9.99 USD plus **Sale pricing** at 5.99 USD for launch (shows customers a discount; end it any time).
     - The price lives only here — changing it later never needs a new app build.
   - **Store listings** → English → paste from `STORE_LISTING.md` → "Premium add-on listing". Save.
6. **Don't submit the add-on yet** — submit it right after the app (Part G).

## Part D — Put your Partner Center details into the app (~2 minutes)

1. Partner Center → your app → **Product management** → **Product identity**. You'll see three values:
   - `Package/Identity/Name` (e.g. `12345YourName.Spaceful`)
   - `Package/Identity/Publisher` (e.g. `CN=1A2B3C4D-....`)
   - `Package/Properties/PublisherDisplayName` (your publisher display name)
2. Run (replace the four values with yours, keep the quotes):
```
powershell -ExecutionPolicy Bypass -File tools\Set-StoreIdentity.ps1 -IdentityName "12345YourName.Spaceful" -Publisher "CN=1A2B3C4D-5E6F-7A8B-9C0D-1E2F3A4B5C6D" -PublisherDisplayName "Your Name" -PremiumStoreId "9NABCDEFGHIJ"
```
It checks the formats and tells you if anything looks wrong.

## Part E — Build the upload files (~10 minutes, automatic)

Run:
```
powershell -ExecutionPolicy Bypass -File tools\Build-StorePackage.ps1
```
It runs every test, builds both packages, and scans them (no personal data, no developer test code, correct IDs). It **refuses** to finish if anything is wrong.

When it says **Done**, your files are in the folder **`Upload to Partner Center`**:
- `Spaceful.App_1.0.0.0_x64.msixupload` — for normal Windows PCs (Intel/AMD)
- `Spaceful.App_1.0.0.0_arm64.msixupload` — for ARM PCs (e.g. Snapdragon laptops)

## Part F — Fill in the app submission (~30–45 minutes)

Partner Center → your app → **Start submission** (or **Update** on the draft). Complete each section:

### 1. Pricing and availability
- **Markets:** all (default).
- **Visibility:** *Public audience* (or *Private audience* first if you want to test with your own account before the world sees it — recommended, see Part H).
- **Pricing:** Base price **Free**. (People pay for Premium through the add-on.)
- **Free trial:** No free trial.
- Save.

### 2. Properties
- **Category:** *Utilities & tools* → subcategory *File managers*.
- **Privacy policy URL:** required. Easiest free way:
  1. Open Google Docs (or any page host), paste the contents of `PRIVACY.md`.
  2. **File → Share → Publish to web → Publish**, copy the link.
  3. Paste that link here.
- **Website:** optional. **Support contact info:** an email address customers can reach you at.
- **Product declarations:** tick that the app **does not** depend on non-Microsoft drivers or NT services; leave "accessibility guidelines" ticked only if you're comfortable (the app supports screen readers and keyboard).
- **System requirements:** Minimum — Windows 10 version 2004 or later; Memory 4 GB recommended.
- Save.

### 3. Age ratings
- Start the **IARC questionnaire**: category *Utility / productivity*. Answer **No** to violence, sexual content, gambling, user interaction/chat, sharing location, and personal data sharing. Answer **Yes** to "digital purchases" (Premium). You'll typically get **3+ / Everyone**.
- Save.

### 4. Packages
- Drag **both** `.msixupload` files from `Upload to Partner Center` onto the page.
- Wait for both to show as validated (green). Device families: **Windows 10/11 Desktop** ticked.
- Save.

### 5. Store listings
- **English** → paste everything from `STORE_LISTING.md` (description, features, search terms, copyright).
- **Screenshots → Desktop:** upload from the `Store screenshots` folder in the suggested order (at least 1, up to 10).
- Store logos: optional — the app's icons are already inside the package.
- Save.

### 6. Submission options → Notes for certification
Paste:
> No account or sign-in is required. To test Premium, use the "Free · Upgrade" button in the title bar or Settings → Get Premium to purchase the "Spaceful Premium" durable add-on. All processing is local; the app makes no network connections except Microsoft Store licensing.

### 7. Restricted capabilities (appears because the app uses `runFullTrust`)
Paste into the justification box:
> Spaceful is a WinUI 3 desktop application packaged with the Windows App SDK. runFullTrust is required for all packaged WinUI 3 desktop apps. Spaceful uses it to read file-system metadata in folders the user chooses and to move files to the Recycle Bin when the user confirms. It does not elevate, install services or drivers, or access the network beyond Microsoft Store licensing.

## Part G — Submit

1. App page → **Submit to the Store** with **Private audience** (Part F §1) so nobody sees it before Premium is live.
2. Wait for the "published" email. Microsoft won't accept an add-on until its app is published ("You can't submit this add-on until its parent app has been published").
3. Add-on page (Spaceful Premium) → complete its **Age ratings** too → **Submit to the Store**. Wait for it to publish.
4. Test (Part H), then switch the app to **Public audience**.
3. Certification usually takes **a few hours to 3 business days**. You'll get emails for each stage. If something fails, the email says exactly why — fix it (or ask Claude), rebuild with Part E, and resubmit.

## Part H — Check that buying works (do this before telling anyone)

If you chose **Private audience**:
1. App → Pricing and availability → Private audience → add your own Microsoft account email.
2. Once published, open the Store link from the email/Partner Center on your PC, install Spaceful.
3. Partner Center → Add-ons → Spaceful Premium → **Promo codes** → create one code (lets you "buy" without paying).
4. In Spaceful click **Free · Upgrade → Buy in Microsoft Store**, redeem the code in the Store window.
5. Check: Premium unlocks; closing the purchase window without buying keeps you Free; airplane mode after buying keeps Premium; **Settings → Restore purchase** works.
6. When happy: Pricing and availability → **Public audience** → submit the update.

## Updating the app later
1. Bump the version in **two places**: `Directory.Build.props` (`<VersionPrefix>1.0.1</VersionPrefix>`) and `src/Spaceful.App/Package.appxmanifest` (`Version="1.0.1.0"` — last number always 0).
2. Run Part E again, then in Partner Center → **Update** → Packages → upload the new files (remove the old ones) → Submit.

## Why nobody can get Premium for free
- The app only unlocks Premium when **Microsoft Store itself** says the account owns the add-on. Nothing on the PC (settings, files, database) can unlock it.
- The test-only "fake Store" used during development is **not included** in the Store build; `Build-StorePackage.ps1` checks this on every build.
- The Store build **refuses to build** with placeholder IDs, so you can't accidentally upload a version where purchases don't work.
- Microsoft never charges twice for the same Premium add-on, and the app never shows the purchase window to someone who already owns it.
