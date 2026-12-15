using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using OnlineStore.Data;
using OnlineStore.Localization;
using OnlineStore.Models;

namespace OnlineStore.Services;

/// <summary>Questions buyers ask on a product page and the store's answers.</summary>
public interface IQuestionService
{
    Task<ServiceResult<ProductQuestion>> AskAsync(int productId, string askerId, string? text);
    Task<ServiceResult<ProductQuestion>> AnswerAsync(string sellerId, int questionId, string? text);
    Task<ServiceResult> SetHiddenAsync(int questionId, bool hidden);
    Task<int> UnansweredCountAsync(string sellerId);
}

public class QuestionService(ApplicationDbContext db, INotifier notifier, IStringLocalizer<SharedResource> L) : IQuestionService
{
    public async Task<ServiceResult<ProductQuestion>> AskAsync(int productId, string askerId, string? text)
    {
        ServiceResult<ProductQuestion> Fail(string e) => ServiceResult<ProductQuestion>.Fail(e);
        text = text?.Trim() ?? "";
        if (text.Length is < 5 or > 500) return Fail(L["Please write your question (5 to 500 characters)."]);
        var product = await db.Products.AsNoTracking().Visible().FirstOrDefaultAsync(p => p.ProductId == productId);
        if (product is null) return Fail(L["Product not found."]);
        if (product.SellerId == askerId) return Fail(L["You can't ask a question about your own product."]);
        var since = DateTime.UtcNow.AddDays(-1);
        if (await db.ProductQuestions.CountAsync(q => q.AskerId == askerId && q.CreatedAtUtc > since) >= ProductQuestion.MaxPerDay)
            return Fail(L["You can ask up to {0} questions a day. Please try again tomorrow.", ProductQuestion.MaxPerDay]);
        if (await db.ProductQuestions.AnyAsync(q => q.ProductId == productId && q.AskerId == askerId && q.AnsweredAtUtc == null && q.Question == text))
            return Fail(L["You already asked this question. The store will answer soon."]);
        var q = new ProductQuestion { ProductId = productId, AskerId = askerId, Question = text };
        db.ProductQuestions.Add(q);
        await db.SaveChangesAsync();
        await notifier.QuestionAskedAsync(q.ProductQuestionId);
        return ServiceResult<ProductQuestion>.Ok(q);
    }

    public async Task<ServiceResult<ProductQuestion>> AnswerAsync(string sellerId, int questionId, string? text)
    {
        text = text?.Trim() ?? "";
        if (text.Length is < 1 or > 1000) return ServiceResult<ProductQuestion>.Fail(L["Please write an answer (up to 1,000 characters)."]);
        var q = await db.ProductQuestions.Include(x => x.Product).FirstOrDefaultAsync(x => x.ProductQuestionId == questionId && x.Product!.SellerId == sellerId);
        if (q is null) return ServiceResult<ProductQuestion>.Fail(L["Question not found."]);
        var first = q.AnsweredAtUtc is null;
        q.Answer = text;
        q.AnsweredAtUtc = DateTime.UtcNow;
        await db.SaveChangesAsync();
        if (first && !q.IsHidden) await notifier.QuestionAnsweredAsync(q.ProductQuestionId);   // a changed answer is not e-mailed again
        return ServiceResult<ProductQuestion>.Ok(q);
    }

    public async Task<ServiceResult> SetHiddenAsync(int questionId, bool hidden)
    {
        var q = await db.ProductQuestions.FindAsync(questionId);
        if (q is null) return ServiceResult.Fail(L["Question not found."]);
        q.IsHidden = hidden;
        await db.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    public Task<int> UnansweredCountAsync(string sellerId) =>
        db.ProductQuestions.CountAsync(q => q.Product!.SellerId == sellerId && q.AnsweredAtUtc == null && !q.IsHidden);
}
