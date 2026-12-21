using System;
using System.Collections.Generic;
using System.Linq;
using Bilibili.Community.Service.Dm.V1;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace BiliLite.Models.Common.Danmaku
{
    internal sealed class InteractiveDanmaku
    {
        public CommandDm Command { get; private set; }
        public bool IsGrade => Command.Command == "#GRADE#";
        public long Id { get; private set; }
        public string Question { get; private set; }
        public int Duration { get; private set; }
        public int VoteType { get; private set; }
        public List<VoteOption> Options { get; } = new List<VoteOption>();
        public int RecordedChoice { get; private set; }
        public long? GradeCount { get; private set; }
        public double? AverageGrade { get; private set; }

        public int SelectedChoice { get; set; }
        public int AcknowledgedChoice { get; set; }
        public int Participation => RecordedChoice != 0 ? RecordedChoice : AcknowledgedChoice;
        public bool Submitting { get; set; }
        public bool Uncertain { get; set; }

        public bool VisibleAt(double milliseconds) =>
            milliseconds >= Command.Progress && milliseconds < (long)Command.Progress + Duration;

        public bool SupportsChoice(int choice) => IsGrade
            ? choice >= 2 && choice <= 10 && choice % 2 == 0
            : Options.Any(option => option.Id == choice && !option.RequiresText);

        public static InteractiveDanmaku Parse(CommandDm command)
        {
            if (command.Progress < 0 || (command.Command != "#VOTE#" && command.Command != "#GRADE#")) return null;

            try
            {
                var extra = JObject.Parse(command.Extra);
                var card = new InteractiveDanmaku { Command = command };
                card.Id = ReadValue<long>(extra, card.IsGrade ? "grade_id" : "vote_id") ?? 0;
                if (card.Id <= 0) return null;
                var question = extra[card.IsGrade ? "msg" : "question"];
                card.Question = question?.Type == JTokenType.String && !string.IsNullOrWhiteSpace(question.Value<string>())
                    ? question.Value<string>() : command.Content;
                card.Duration = (int)Math.Max(1, Math.Min(600000, ReadValue<long>(extra, "duration") ?? 5000));

                if (card.IsGrade)
                {
                    card.RecordedChoice = ReadValue<int>(extra, "mid_score") ?? 0;
                    if (card.RecordedChoice < 0 || card.RecordedChoice > 10) return null;
                    var count = ReadValue<long>(extra, "count");
                    if (count >= 0) card.GradeCount = count;
                    var average = ReadValue<double>(extra, "avg_score");
                    if (average >= 0 && average <= 10) card.AverageGrade = average;
                }
                else
                {
                    card.RecordedChoice = ReadValue<int>(extra, "my_vote") ?? 0;
                    card.VoteType = ReadValue<int>(extra, "vote_type") ?? 0;
                    if (extra["options"] is JArray options)
                    {
                        foreach (var option in options.OfType<JObject>())
                        {
                            var id = ReadValue<int>(option, "idx") ?? 0;
                            if (id <= 0 || option["desc"]?.Type != JTokenType.String) continue;
                            card.Options.Add(new VoteOption
                            {
                                Id = id,
                                Description = option.Value<string>("desc"),
                                Count = Math.Max(0, ReadValue<long>(option, "cnt") ?? 0),
                                RequiresText = ReadValue<bool>(option, "has_self_def") ?? false,
                            });
                        }
                    }
                    if (card.Options.Count == 0) return null;
                }
                return card;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        private static T? ReadValue<T>(JObject source, string name) where T : struct
        {
            try
            {
                return source[name] is JValue ? source.Value<T?>(name) : null;
            }
            catch (FormatException) { return null; }
            catch (OverflowException) { return null; }
            catch (InvalidCastException) { return null; }
        }

        internal sealed class VoteOption
        {
            public int Id { get; set; }
            public string Description { get; set; }
            public long Count { get; set; }
            public bool RequiresText { get; set; }
        }
    }
}
