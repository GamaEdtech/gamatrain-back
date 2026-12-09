namespace GamaEdtech.Application.Service
{
    using System.Globalization;
    using System.Net;
    using System.Text;

    using GamaEdtech.Domain.Enumeration;

    /// <summary>
    /// The practice reminder email: a big streak flame (or the goal), today's progress, how close the next level is and a
    /// question from the player's subject to tempt them back. Pure, tested in <c>PracticeRulesTests</c>; checked visually
    /// with <c>admin/practice/reminders/preview</c>. Table layout and inline styles, the way email clients need it.
    /// </summary>
    internal static class PracticeEmailBuilder
    {
        private const string Ink = "#14213D";
        private const string Muted = "#5B6478";
        private const string Ground = "#EEF3FA";
        private const string Night = "#0E1726";
        private const string Lime = "#C6F36B";
        private const string Flame = "#FF8A3D";
        private const string Track = "#E3E8F0";

        public sealed class Input
        {
            public required PracticeReminderKind Kind { get; init; }

            public string? FirstName { get; init; }

            public int Streak { get; init; }

            public int Freezes { get; init; }

            public int GoalMinutes { get; init; }

            public int SecondsToday { get; init; }

            public int Level { get; init; }

            public long XpToNextLevel { get; init; }

            public string? SyllabusTitle { get; init; }

            public Teaser? Teaser { get; init; }

            public required string GameUrl { get; init; }

            public required string UnsubscribeUrl { get; init; }

            public required string Site { get; init; }
        }

        public sealed record Teaser(string Question, IReadOnlyList<string> Options);

        public sealed record Email(string Subject, string Html);

        public static Email Reminder(Input input)
        {
            var name = string.IsNullOrWhiteSpace(input.FirstName) ? "there" : input.FirstName.Trim();
            var minutesLeft = Math.Max(1, (int)Math.Ceiling(((input.GoalMinutes * 60) - input.SecondsToday) / 60.0));
            var (subject, headline, lead, preheader) = Copy(input, minutesLeft);

            var body = new StringBuilder()
                .Append(Hero(input))
                .Append($"<tr><td style=\"padding:28px 32px 0;font-size:14px;color:{Muted}\">Hi {Encode(name)},</td></tr>")
                .Append($"<tr><td style=\"padding:6px 32px 0;font-size:24px;line-height:1.25;font-weight:bold;color:{Ink}\">{Encode(headline)}</td></tr>")
                .Append($"<tr><td style=\"padding:8px 32px 0;font-size:15px;line-height:1.55;color:{Muted}\">{Encode(lead)}</td></tr>")
                .Append(Progress(input))
                .Append(TeaserCard(input))
                .Append($"<tr><td align=\"center\" style=\"padding:26px 32px 0\"><a href=\"{Attribute(input.GameUrl)}\" style=\"display:inline-block;background:{Lime};color:{Night};font-size:17px;font-weight:bold;text-decoration:none;padding:15px 34px;border-radius:12px\">{(input.Kind == PracticeReminderKind.StreakAtRisk ? "Save my streak" : "Play 5 minutes")}</a></td></tr>")
                .Append($"<tr><td align=\"center\" style=\"padding:10px 32px 0;font-size:12px;color:{Muted}\">Level {input.Level} · {N(input.XpToNextLevel)} XP to level {input.Level + 1}</td></tr>");

            var footer = $"You get this because you turned on practice reminders. At most one a day, at 6 pm your time.<br><a href=\"{Attribute(input.UnsubscribeUrl)}\" style=\"color:{Muted}\">Stop these reminders</a>";
            return new(subject, Page(input.Site, body.ToString(), footer, preheader));
        }

        private static (string Subject, string Headline, string Lead, string Preheader) Copy(Input input, int minutesLeft)
        {
            var subjectLine = input.SyllabusTitle is { Length: > 0 } s ? $" in {s}" : string.Empty;
            if (input.Kind == PracticeReminderKind.StreakAtRisk)
            {
                var days = input.Streak == 1 ? "1-day" : $"{input.Streak}-day";
                return (
                    $"🔥 Your {days} streak ends at midnight",
                    $"Keep your {days} streak alive",
                    $"{minutesLeft} more minute{(minutesLeft == 1 ? string.Empty : "s")} of practice{subjectLine} today and the flame keeps burning.",
                    $"{minutesLeft} minutes today keeps your {days} streak.");
            }

            if (input.Kind == PracticeReminderKind.ComeBack)
            {
                return (
                    "🎯 We saved your spot. One round to get back in",
                    "Your next level is waiting",
                    $"It's been a week. One short round{subjectLine} is all it takes to start a new streak.",
                    "One round, about five minutes.");
            }

            return (
                $"⚡ {input.GoalMinutes} minutes today{subjectLine}?",
                "Today's goal is still open",
                $"Play {minutesLeft} minute{(minutesLeft == 1 ? string.Empty : "s")} today to start a streak. Every day in a row grows the flame.",
                "Can you answer today's question?");
        }

        private static string Hero(Input input)
        {
            var big = input.Kind == PracticeReminderKind.StreakAtRisk ? N(input.Streak) : $"{input.GoalMinutes}";
            var label = input.Kind == PracticeReminderKind.StreakAtRisk ? "day streak" : "minute goal";
            var plural = input.Freezes == 1 ? string.Empty : "s";
            var freezes = input.Kind == PracticeReminderKind.StreakAtRisk && input.Freezes > 0
                ? $"<div style=\"padding-top:10px;font-size:12px;color:#B9C6DA\">{input.Freezes} streak freeze{plural} held</div>"
                : string.Empty;
            return $"<tr><td align=\"center\" style=\"background:{Night};padding:34px 24px 30px\">"
                + $"<div style=\"font-size:46px;line-height:1\">{(input.Kind == PracticeReminderKind.StreakAtRisk ? "🔥" : "⚡")}</div>"
                + $"<div style=\"font-size:64px;line-height:1.05;font-weight:bold;color:{(input.Kind == PracticeReminderKind.StreakAtRisk ? Flame : Lime)};padding-top:6px\">{big}</div>"
                + $"<div style=\"font-size:13px;letter-spacing:2px;text-transform:uppercase;color:#B9C6DA;padding-top:4px\">{label}</div>"
                + freezes
                + "</td></tr>";
        }

        private static string Progress(Input input)
        {
            var goal = Math.Max(1, input.GoalMinutes * 60);
            var percent = Math.Clamp(input.SecondsToday * 100 / goal, 0, 100);
            var done = input.SecondsToday / 60;
            var fill = percent == 0 ? string.Empty : $"<td width=\"{percent}%\" style=\"background:{Lime};height:12px;font-size:0;line-height:0\">&nbsp;</td>";
            var rest = percent == 100 ? string.Empty : "<td style=\"height:12px;font-size:0;line-height:0\">&nbsp;</td>";
            return $"<tr><td style=\"padding:22px 32px 0\"><table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\">"
                + $"<tr><td style=\"font-size:13px;color:{Ink};padding-bottom:6px;font-weight:bold\">Today's goal</td><td align=\"right\" style=\"font-size:13px;color:{Muted};padding-bottom:6px\">{done} of {input.GoalMinutes} min</td></tr>"
                + $"<tr><td colspan=\"2\"><table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"background:{Track};border-radius:6px\"><tr>{fill}{rest}</tr></table></td></tr>"
                + "</table></td></tr>";
        }

        private static string TeaserCard(Input input)
        {
            if (input.Teaser is not { } teaser || string.IsNullOrWhiteSpace(teaser.Question))
            {
                return string.Empty;
            }

            var letters = "ABCD";
            var options = string.Concat(teaser.Options.Select((t, i) => string.IsNullOrWhiteSpace(t) ? string.Empty
                : $"<tr><td style=\"padding:4px 0\"><a href=\"{Attribute(input.GameUrl)}\" style=\"display:block;text-decoration:none;background:#FFFFFF;border:1px solid {Track};border-radius:10px;padding:10px 12px;font-size:14px;color:{Ink}\"><b style=\"color:{Muted}\">{letters[i]}</b>&nbsp;&nbsp;{Encode(Shorten(t, 90))}</a></td></tr>"));
            return $"<tr><td style=\"padding:24px 32px 0\"><table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"background:{Ground};border-radius:14px\"><tr><td style=\"padding:18px\">"
                + $"<div style=\"font-size:12px;font-weight:bold;letter-spacing:1px;text-transform:uppercase;color:{Muted};padding-bottom:8px\">Today's question</div>"
                + $"<div style=\"font-size:16px;line-height:1.45;font-weight:bold;color:{Ink};padding-bottom:10px\">{Encode(Shorten(teaser.Question, 220))}</div>"
                + $"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\">{options}</table>"
                + $"<div style=\"font-size:12px;color:{Muted};padding-top:8px\">Tap an answer to find out in the game.</div>"
                + "</td></tr></table></td></tr>";
        }

        private static string Page(string site, string body, string footer, string preheader) =>
            "<!doctype html><html lang=\"en\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\"></head>"
            + $"<body style=\"margin:0;padding:0;background:{Ground}\">"
            + $"<div style=\"display:none;max-height:0;overflow:hidden;opacity:0;font-size:1px;line-height:1px;color:{Ground}\">{Encode(preheader)}</div>"
            + $"<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"background:{Ground}\"><tr><td align=\"center\" style=\"padding:24px 12px\">"
            + $"<table role=\"presentation\" width=\"600\" cellpadding=\"0\" cellspacing=\"0\" style=\"width:100%;max-width:600px;font-family:Arial,Helvetica,sans-serif;color:{Ink}\">"
            + $"<tr><td style=\"padding:0 8px 16px\"><a href=\"{Attribute(site)}\"><img src=\"{Attribute($"{site}/images/gamatrain-logo-black.png")}\" width=\"106\" height=\"32\" alt=\"GamaTrain\" style=\"display:block;border:0\"></a></td></tr>"
            + "<tr><td style=\"background:#FFFFFF;border-radius:16px;overflow:hidden\"><table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\">"
            + body
            + "<tr><td style=\"height:32px;font-size:0;line-height:0\">&nbsp;</td></tr></table></td></tr>"
            + $"<tr><td align=\"center\" style=\"padding:20px 24px 0;font-size:12px;line-height:1.6;color:{Muted}\">{footer}</td></tr>"
            + "</table></td></tr></table></body></html>";

        private static string Shorten(string text, int max) => text.Length <= max ? text : string.Concat(text.AsSpan(0, max - 1).TrimEnd(), "…");

        private static string N(long value) => value.ToString("N0", CultureInfo.InvariantCulture);

        private static string Encode(string? text) => WebUtility.HtmlEncode(text ?? string.Empty);

        private static string Attribute(string url) => WebUtility.HtmlEncode(url);
    }
}
