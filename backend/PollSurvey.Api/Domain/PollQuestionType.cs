namespace PollSurvey.Api.Domain;

public enum PollQuestionType : byte
{
    SingleChoice = 1,
    YesNo = 2,
    Rating = 3,
    OpenText = 4
}
