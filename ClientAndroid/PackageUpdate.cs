using Android.App;
using Android.Content;
using Android.Content.PM;
using Client.Platform;
using System;
using System.IO;

namespace Client.Phone
{
    /// <summary>
    /// Phase 10: the update also brings the app itself (Zircon.apk, next to Data): the server lets in only the version it holds,
    /// so a different one is installed over this one. Android asks the owner, and takes only a package signed with the same key.
    /// </summary>
    internal static class PackageUpdate
    {
        private const string Done = "org.zircon.client.INSTALLED";

        /// <summary>The downloaded package when it is another one than the installed; else null.</summary>
        public static string Waiting(Context context, string folder)
        {
            string file = Path.Combine(folder, "Zircon.apk");
            return PhoneStart.Differs(file, context.PackageCodePath) ? file : null;
        }

        /// <summary>Hands the package to Android; what it says comes to <see cref="Answer"/>.</summary>
        public static void Install(Activity activity, string file)
        {
            PackageInstaller installer = activity.PackageManager.PackageInstaller;
            using var wanted = new PackageInstaller.SessionParams(PackageInstallMode.FullInstall);
            wanted.SetAppPackageName(activity.PackageName);
            int id = installer.CreateSession(wanted);
            using PackageInstaller.Session session = installer.OpenSession(id);
            try
            {
                using (Stream to = session.OpenWrite("Zircon", 0, new FileInfo(file).Length))
                {
                    using (FileStream from = File.OpenRead(file)) from.CopyTo(to);
                    session.Fsync(to);
                }
                var flags = PendingIntentFlags.UpdateCurrent;
                if (OperatingSystem.IsAndroidVersionAtLeast(31)) flags |= PendingIntentFlags.Mutable; // Android writes its answer into it
                var back = new Intent(activity, activity.Class).SetAction(Done).AddFlags(ActivityFlags.SingleTop);
                session.Commit(PendingIntent.GetActivity(activity, id, back, flags).IntentSender);
            }
            catch { session.Abandon(); throw; }
        }

        /// <summary>Android's answer: false when the intent is something else. <paramref name="error"/>: why it was not installed.</summary>
        public static bool Answer(Activity activity, Intent intent, out string error)
        {
            error = null;
            if (intent?.Action != Done) return false;
            var status = (PackageInstallStatus)intent.GetIntExtra(PackageInstaller.ExtraStatus, (int)PackageInstallStatus.Failure);
            if (status == PackageInstallStatus.PendingUserAction)
            {
#pragma warning disable CS0618, CA1422 // the typed call exists only from Android 13 on
                if (intent.GetParcelableExtra(Intent.ExtraIntent) is Intent ask) activity.StartActivity(ask);
#pragma warning restore CS0618, CA1422
            }
            else if (status != PackageInstallStatus.Success)
                error = intent.GetStringExtra(PackageInstaller.ExtraStatusMessage) ?? status.ToString();
            return true;
        }
    }
}
