using Bowen.Core.Models;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Bowen.WinUI.ViewModels;

/// <summary>可更新的评论行；列表和详情共用它，让点赞状态保持一致。</summary>
public sealed partial class SongCommentRow : ObservableObject
{
    /// <summary>与 <c>Formats.CommentCollapsedLines</c> 保持一致。</summary>
    private const int CollapsedLineCount = 5;

    private SongComment _comment;
    private readonly SongCommentsViewModel _owner;

    public SongCommentRow(SongComment comment, SongCommentsViewModel owner, int page, SongCommentSort sort)
    {
        _comment = comment;
        _owner = owner;
        SourcePage = page;
        SourceSort = sort;
        ContentHasMoreLines = HasExtraLines(comment.Content);
    }

    public SongComment Comment => _comment;
    public long Id => _comment.Id;
    public long ParentId => _comment.ParentId;
    public bool IsReply => ParentId > 0;
    public string Nickname => _comment.Nickname;
    public Uri? AvatarUri => _comment.AvatarUri;
    public string Content => _comment.Content;
    public Uri? ImageUri => _comment.ImageUri;
    public bool HasImage => ImageUri is not null;
    public string PublishTime => _comment.PublishTime;
    public string Location => _comment.Location;
    public long LikeCount => _comment.LikeCount;
    public long ReplyCount => _comment.ReplyCount;
    public bool IsLiked => _comment.IsLiked;
    public string ReplyCaption => string.IsNullOrWhiteSpace(_comment.ReplyNickname) ? "" : $"回复 @{_comment.ReplyNickname}";
    public bool HasReplyCaption => ReplyCaption.Length > 0;
    public bool HasReplies => ReplyCount > 0;
    public bool ShowReplyAction => !IsThreadRoot || IsReply || !HasReplies;
    public string ReplyActionText => !IsReply && HasReplies ? "查看" : "回复";
    public IAsyncRelayCommand ReplyActionCommand => !IsReply && HasReplies ? DetailCommand : ReplyCommand;

    /// <summary>「N 条回复」的展示文案。无可点语义 —— 入口是旁边那颗「查看」。</summary>
    public string ReplyCountText => HasReplies ? $"{ReplyCount:N0} 条回复" : "";

    /// <summary>正文展开按钮的文案。</summary>
    public string ContentToggleText => IsContentExpanded ? "收起" : "更多";
    public string LikeActionText => IsLiking ? "处理中" : $"{(IsLiked ? "取消点赞" : "点赞")}，{LikeCount:N0} 个赞";
    public int SourcePage { get; }
    public SongCommentSort SourceSort { get; }
    public IAsyncRelayCommand LikeCommand => field ??= new AsyncRelayCommand(() => _owner.ToggleLikeAsync(this), () => !IsLiking);
    public IAsyncRelayCommand DetailCommand => field ??= new AsyncRelayCommand(() => _owner.OpenThreadAsync(this));
    public IAsyncRelayCommand ReplyCommand => field ??= new AsyncRelayCommand(() => _owner.ReplyToAsync(this));
    private IRelayCommand? _imageCommand;
    public IRelayCommand ImageCommand => _imageCommand ??= new RelayCommand(() => _owner.OpenImage(ImageUri), () => HasImage);
    public IRelayCommand ToggleContentCommand => field ??= new RelayCommand(() => IsContentExpanded = !IsContentExpanded);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(LikeActionText))]
    [NotifyCanExecuteChangedFor(nameof(LikeCommand))]
    public partial bool IsLiking { get; set; }

    /// <summary>正文是否已展开。折叠态由模板限制行数，展开后不再截断。</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ContentToggleText))]
    [NotifyPropertyChangedFor(nameof(ShowContentToggle))]
    public partial bool IsContentExpanded { get; set; }

    /// <summary>
    /// 正文在折叠态下是否真的超出了行数上限。
    /// </summary>
    /// <remarks>
    /// 只有模板里那个 <c>TextBlock</c> 量得出来（<c>IsTextTrimmed</c>），所以由它的 SizeChanged 回写。
    /// 不这么做的替代方案是按字符数猜，长英文和中文混排时会猜错。
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowContentToggle))]
    public partial bool IsContentTrimmed { get; set; }

    /// <summary>
    /// 正文的显式换行是否已超过折叠行数。
    /// </summary>
    /// <remarks>
    /// 只做确定性兜底：6 行以上一定有内容被折叠。换行不足时由模板里
    /// <c>TextBlock</c> 的量算结果（<see cref="IsContentTrimmed"/>）决定。
    /// </remarks>
    public bool ContentHasMoreLines { get; private set; }

    private static bool HasExtraLines(string text)
    {
        var breaks = 0;
        foreach (var character in text)
            if (character == '\n' && ++breaks == CollapsedLineCount) return true;
        return false;
    }

    /// <summary>「更多 / 收起」这颗按钮要不要露出来。展开态要留着，否则点开就收不回去了。</summary>
    public bool ShowContentToggle => IsContentTrimmed || IsContentExpanded || ContentHasMoreLines;

    /// <summary>
    /// 这一行是不是「评论详情」顶部的那一条。
    /// </summary>
    /// <remarks>
    /// 详情页下方就是回复列表，头部那一行不用再给「查看」。模板按它隐藏那颗按钮。
    /// 列表与详情共用同一个实例，所以置位与复位由 <c>SongCommentsViewModel.SetThreadRoot</c> 成对管理 ——
    /// 漏掉复位会让列表里那一条也丢掉「查看」。
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowReplyAction))]
    public partial bool IsThreadRoot { get; set; }

    public void Update(SongComment comment)
    {
        if (comment.Id != Id) throw new ArgumentException("不能替换成另一条评论。", nameof(comment));
        var previous = _comment;
        if (previous == comment) return;
        _comment = comment;
        if (previous.Content != comment.Content)
        {
            ContentHasMoreLines = HasExtraLines(comment.Content);
            IsContentTrimmed = false;
        }
        OnPropertyChanged(nameof(Comment));
        if (previous.ParentId != comment.ParentId || previous.ReplyCount != comment.ReplyCount)
        {
            OnPropertyChanged(nameof(ShowReplyAction));
            OnPropertyChanged(nameof(ReplyActionText));
            OnPropertyChanged(nameof(ReplyActionCommand));
        }
        if (previous.ParentId != comment.ParentId)
        {
            OnPropertyChanged(nameof(ParentId));
            OnPropertyChanged(nameof(IsReply));
        }
        if (previous.LikeCount != comment.LikeCount || previous.IsLiked != comment.IsLiked)
        {
            OnPropertyChanged(nameof(LikeCount));
            OnPropertyChanged(nameof(IsLiked));
            OnPropertyChanged(nameof(LikeActionText));
        }
        if (previous.ReplyCount != comment.ReplyCount)
        {
            OnPropertyChanged(nameof(ReplyCount));
            OnPropertyChanged(nameof(HasReplies));
            OnPropertyChanged(nameof(ReplyCountText));
        }
        if (previous.Content != comment.Content)
        {
            OnPropertyChanged(nameof(Content));
            OnPropertyChanged(nameof(ContentHasMoreLines));
            OnPropertyChanged(nameof(ShowContentToggle));
        }
        if (previous.Nickname != comment.Nickname) OnPropertyChanged(nameof(Nickname));
        if (previous.AvatarUri != comment.AvatarUri) OnPropertyChanged(nameof(AvatarUri));
        if (previous.PublishTime != comment.PublishTime) OnPropertyChanged(nameof(PublishTime));
        if (previous.Location != comment.Location) OnPropertyChanged(nameof(Location));
        if (previous.ReplyNickname != comment.ReplyNickname)
        {
            OnPropertyChanged(nameof(ReplyCaption));
            OnPropertyChanged(nameof(HasReplyCaption));
        }
        if (previous.ImageUri != comment.ImageUri)
        {
            OnPropertyChanged(nameof(ImageUri));
            OnPropertyChanged(nameof(HasImage));
            _imageCommand?.NotifyCanExecuteChanged();
        }
    }
}
