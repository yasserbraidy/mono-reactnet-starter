using FluentValidation;
using Microsoft.Extensions.Options;
using Core.Application.Common.Options;

namespace Core.Application.Features.Media.Commands.CreateMediaUpload;

public sealed class CreateMediaUploadCommandValidator : AbstractValidator<CreateMediaUploadCommand>
{
    public CreateMediaUploadCommandValidator(IOptions<MediaOptions> options)
    {
        var media = options.Value;
        RuleFor(x => x.Kind).IsInEnum();
        RuleFor(x => x.MimeType).NotEmpty().Must(t => media.AllowedImageTypes.Contains(t, StringComparer.OrdinalIgnoreCase))
            .WithMessage("The file type is not allowed. Use JPEG, PNG or WebP.");
        RuleFor(x => x.SizeBytes).GreaterThan(0).LessThanOrEqualTo(media.MaxImageBytes).WithMessage($"The image must be at most {media.MaxImageBytes} bytes.");
        RuleFor(x => x.Width).InclusiveBetween(1, media.MaxImageWidth);
        RuleFor(x => x.Height).InclusiveBetween(1, media.MaxImageHeight);
    }
}
