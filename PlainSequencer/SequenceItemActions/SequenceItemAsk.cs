using Newtonsoft.Json;
using PlainSequencer.Asking;
using PlainSequencer.Logging;
using PlainSequencer.Options;
using PlainSequencer.Recipe;
using PlainSequencer.Scriban;
using PlainSequencer.SequenceItemSupport;
using PlainSequencer.Stuff;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace PlainSequencer.SequenceItemActions
{
    /// <summary>Waits for a person to answer a question. Where it's asked, and which answer is first, is for <see cref="Questions"/></summary>
    public class SequenceItemAsk : SequenceItemAbstract
    {
        private readonly Questions questions;
        private Func<Question> makeQuestion;

        public SequenceItemAsk(ILogSequence logProgress, ISequenceSession session, ICommandLineOptions commandLineOptions, ISequenceItemActionBuilderFactory itemActionBuilderFactory, SequenceItemCreateParams @params, Questions questions)
            : base(logProgress, session, commandLineOptions, itemActionBuilderFactory, @params) => this.questions = questions;

        protected override void Prepare()
        {
            var ask = sequenceItem.ask;
            var scribanModel = MakeScribanModel();

            var text = ScribanUtil.ScribanParse(ask.question, scribanModel).Trim();
            if (text.Length == 0)
                throw new InvalidOperationException($"'{Name}' can't ask its question, because it's blank: {ask.question}");

            var choices = FindChoices(ask, scribanModel);
            var defaultAnswer = ScribanUtil.ScribanParse(ask.default_answer ?? "", scribanModel).Trim();
            if (defaultAnswer.Length > 0 && choices.Any() && !choices.Contains(defaultAnswer))
                throw new InvalidOperationException($"'{Name}' has a default_answer of {defaultAnswer}, which isn't one of its choices: {string.Join(", ", choices)}");

            var pictures = FindPictures(nameof(ask.picture), ask.picture, scribanModel).ToArray();
            foreach (var picture in pictures)
                LogPicture(picture);

            var details = FindDetails(ask, scribanModel);

            // Each retry asks again, so it needs one of its own
            makeQuestion = () => new Question
            {
                Who = Breadcrumb.Position(this, session.SideRunOf) + (Titles?.Title?.Trim() ?? Name),
                Text = text,
                Details = details,
                Choices = choices,
                Pictures = pictures,
                DefaultAnswer = defaultAnswer.Length == 0 ? null : defaultAnswer,
                MaxWaitSeconds = ask.max_wait_seconds
            };
        }

        private static string FindDetails(Ask ask, object scribanModel)
        {
            var found = ScribanUtil.ScribanEvaluate(ask.text ?? "", scribanModel) ?? "";
            // Spaces at the start could be there to line it up
            return (found as string ?? JsonConvert.SerializeObject(found, Formatting.Indented)).Trim('\r', '\n');
        }

        private string[] FindChoices(Ask ask, object scribanModel)
        {
            if (ask.choices is null)
                return Array.Empty<string>();

            var choices = ask.choices
                .SelectMany(template => ScribanUtil.ScribanEvaluate(template ?? "", scribanModel) is var found && found is IEnumerable<object> list and not IDictionary<string, object> ? list : new[] { found })
                .Select(choice => choice switch
                {
                    null => "",
                    string text => text.Trim(),
                    bool isTrue => isTrue ? "true" : "false",
                    // Scriban's objects and lists can be written as text too, but nobody would want to choose from those
                    IFormattable number and not System.Collections.IEnumerable => number.ToString(null, CultureInfo.InvariantCulture),
                    _ => throw new InvalidOperationException($"'{Name}' has choices that aren't text or numbers. Use the part of each to show, such as '{{{{model.items | array.map \"name\"}}}}'")
                })
                .Where(choice => choice.Length > 0)
                .Distinct()
                .ToArray();

            // Rather than let any text be the answer
            return choices.Any() ? choices : throw new InvalidOperationException($"'{Name}' has nothing to choose from, as its choices are blank: {string.Join(", ", ask.choices)}");
        }

        protected override async Task AttemptAsync(CancellationToken cancelToken)
        {
            var question = makeQuestion();
            logProgress.Progress(this, $"Asked: {question.Text}{(question.Choices.Any() ? $"\nChoices: {string.Join(", ", question.Choices)}" : "")}", SequenceProgressLogLevel.Brief);
            if (!string.IsNullOrWhiteSpace(question.Details))
                logProgress.Progress(this, $"With the text:\n{question.Details}", SequenceProgressLogLevel.Diagnostic);

            var answer = await FindAnswerAsync(question, cancelToken);

            TextResponse = answer;
            BytesResponse = SequenceItemStatic.GetBytes(answer);
            ActionResult = answer;

            await DoInlineSavesAsync(sequenceItem.ask, answer, BytesResponse, MakeScribanModel());
        }

        private async Task<string> FindAnswerAsync(Question question, CancellationToken cancelToken)
        {
            if (questions.WhyNobody is string why)
            {
                if (question.DefaultAnswer is null)
                    throw new NoRetryException($"'{Name}' can't ask its question, because {why}");

                logProgress.Progress(this, $"Nobody could be asked, so it's {question.DefaultAnswer}", SequenceProgressLogLevel.Brief);
                return question.DefaultAnswer;
            }

            logProgress.WaitForAnswer(this, true);
            Answer answer;
            try
            {
                answer = await questions.AskAsync(question, cancelToken);
            }
            finally
            {
                logProgress.WaitForAnswer(this, false);
            }

            cancelToken.ThrowIfCancellationRequested();

            var outcome = question.DescribeAnswer(answer);
            if (answer.Text is null)
                throw new InvalidOperationException($"{outcome}\nQuestion: {question.Text}");

            logProgress.Progress(this, outcome, SequenceProgressLogLevel.Brief);
            return answer.Text;
        }
    }
}
