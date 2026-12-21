# Pengujian NUnit Unity (AR POLSRI)

Berkas uji di `Assets/Tests/EditMode/` dan `Assets/Tests/PlayMode/` dijaga dengan `#if ARPOLSRI_NUNIT_ENABLED`
karena Unity Editor mendefinisikan `UNITY_INCLUDE_TESTS` secara default meski paket `com.unity.test-framework` belum terpasang di `Packages/manifest.json`.

Untuk mengaktifkan Test Runner di Unity Editor:
1. Pasang `com.unity.test-framework` (`1.3.x`) lewat **Window -> Package Manager**.
2. Buat `.asmdef` pada `Assets/Scripts`, `Assets/Tests/EditMode`, dan `Assets/Tests/PlayMode`, lalu tambahkan `ARPOLSRI_NUNIT_ENABLED` di **Project Settings -> Player -> Scripting Define Symbols**.
3. Tanpa `com.unity.test-framework`, pengujian regresi tetap dapat dijalankan langsung melalui [Test-Navigation.ps1](../../Tools/Test-Navigation.ps1), [Test-AuditFixes.ps1](../../Tools/Test-AuditFixes.ps1), dan [Test-CampusSimulation.ps1](../../Tools/Test-CampusSimulation.ps1).
