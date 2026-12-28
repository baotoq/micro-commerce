//! Turns an uploaded file into the sizes that the shop shows.

use std::io::Cursor;

use fast_image_resize::Resizer;
use image::metadata::Orientation;
use image::{DynamicImage, ImageDecoder, ImageError, ImageFormat, ImageReader, Limits};

/// The widths that every image is kept in. A smaller image keeps its own width.
pub const WIDTHS: [u32; 3] = [320, 800, 1600];

/// More than any phone's usual photo, and little enough to unpack within the service's memory (039 FR-002).
const MAX_PIXELS: u64 = 25_000_000;

/// An image with 16 bits per color needs twice the memory of an ordinary one.
const MAX_UNPACKED_BYTES: u64 = MAX_PIXELS * 4;

/// The longest side that WebP can store.
const MAX_SIDE: u32 = 16_383;

const QUALITY: f32 = 80.0;

/// Why a file can't be used.
#[derive(Debug, PartialEq, Eq)]
pub enum Refusal {
    /// Judged by the content, not by the name.
    NotAnImage,
    TooManyPixels,
}

/// One image as WebP, in the order of [`WIDTHS`].
pub type Sizes = [Vec<u8>; WIDTHS.len()];

/// Reads a JPEG, PNG or WebP file and makes all sizes of it. Only the pixels are kept, so what a camera adds, such as
/// where the photo was taken, is gone.
pub fn resize(file: &[u8]) -> Result<Sizes, Refusal> {
    let (mut picture, orientation) = unpack(file)?;

    let mut sizes = Sizes::default();
    // Each size is made from the next larger one, which is quicker than starting from the original each time.
    for (size, width) in sizes.iter_mut().zip(WIDTHS).rev() {
        picture = shrink(picture, width, orientation)?;
        *size = encode(&picture, orientation)?;
    }
    Ok(sizes)
}

fn unpack(file: &[u8]) -> Result<(DynamicImage, Orientation), Refusal> {
    let mut reader = ImageReader::new(Cursor::new(file)).with_guessed_format().map_err(|_| Refusal::NotAnImage)?;
    if !matches!(reader.format(), Some(ImageFormat::Jpeg | ImageFormat::Png | ImageFormat::WebP)) {
        return Err(Refusal::NotAnImage);
    }
    let mut limits = Limits::default();
    limits.max_image_width = Some(MAX_SIDE);
    limits.max_image_height = Some(MAX_SIDE);
    reader.limits(limits);

    // Reads only the header. The size it names is judged before memory is set aside for the pixels.
    let mut decoder = reader.into_decoder().map_err(refuse)?;
    let (width, height) = decoder.dimensions();
    if u64::from(width) * u64::from(height) > MAX_PIXELS || decoder.total_bytes() > MAX_UNPACKED_BYTES {
        return Err(Refusal::TooManyPixels);
    }
    let orientation = decoder.orientation().unwrap_or(Orientation::NoTransforms);
    let picture = DynamicImage::from_decoder(decoder).map_err(refuse)?;
    Ok((picture, orientation))
}

/// Makes the picture as wide as asked once it is turned the right way up, never wider than it is.
fn shrink(picture: DynamicImage, width: u32, orientation: Orientation) -> Result<DynamicImage, Refusal> {
    let shown_width = if on_its_side(orientation) { picture.height() } else { picture.width() };
    if shown_width <= width {
        return Ok(picture);
    }
    let scaled = |side: u32| {
        let side = u64::from(side) * u64::from(width);
        let rounded = (side + u64::from(shown_width) / 2) / u64::from(shown_width);
        u32::try_from(rounded).unwrap_or(MAX_SIDE).max(1)
    };
    let mut smaller = DynamicImage::new(scaled(picture.width()), scaled(picture.height()), picture.color());
    Resizer::new().resize(&picture, &mut smaller, None).map_err(|_| Refusal::NotAnImage)?;
    Ok(smaller)
}

fn encode(picture: &DynamicImage, orientation: Orientation) -> Result<Vec<u8>, Refusal> {
    // Turned only now, when the picture is small: turning makes a copy.
    let turned = |mut upright: DynamicImage| {
        upright.apply_orientation(orientation);
        upright
    };
    let encoded = if picture.color().has_alpha() {
        let pixels = turned(picture.to_rgba8().into()).into_rgba8();
        webp::Encoder::from_rgba(&pixels, pixels.width(), pixels.height()).encode_simple(false, QUALITY)
    } else {
        let pixels = turned(picture.to_rgb8().into()).into_rgb8();
        webp::Encoder::from_rgb(&pixels, pixels.width(), pixels.height()).encode_simple(false, QUALITY)
    };
    encoded.map(|webp| webp.to_vec()).map_err(|_| Refusal::NotAnImage)
}

fn on_its_side(orientation: Orientation) -> bool {
    matches!(
        orientation,
        Orientation::Rotate90 | Orientation::Rotate270 | Orientation::Rotate90FlipH | Orientation::Rotate270FlipH
    )
}

#[allow(clippy::needless_pass_by_value)] // For map_err.
fn refuse(error: ImageError) -> Refusal {
    match error {
        ImageError::Limits(_) => Refusal::TooManyPixels,
        _ => Refusal::NotAnImage,
    }
}
