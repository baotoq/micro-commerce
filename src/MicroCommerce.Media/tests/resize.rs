//! What becomes of an uploaded file.

use std::io::Cursor;

use image::codecs::jpeg::JpegEncoder;
use image::codecs::png::PngEncoder;
use image::{DynamicImage, ExtendedColorType, ImageEncoder, ImageFormat, Rgb, RgbImage, Rgba, RgbaImage};
use media::resize::{Refusal, WIDTHS, resize};

const RED: Rgb<u8> = Rgb([220, 30, 30]);
const BLUE: Rgb<u8> = Rgb([30, 30, 220]);

/// Red on the left half, blue on the right.
fn two_colors(width: u32, height: u32) -> RgbImage {
    RgbImage::from_fn(width, height, |x, _| if x < width / 2 { RED } else { BLUE })
}

fn file(picture: impl Into<DynamicImage>, format: ImageFormat) -> Vec<u8> {
    let mut file = Cursor::new(Vec::new());
    picture.into().write_to(&mut file, format).unwrap();
    file.into_inner()
}

fn open(webp: &[u8]) -> DynamicImage {
    image::load_from_memory_with_format(webp, ImageFormat::WebP).unwrap()
}

fn is_near(actual: Rgb<u8>, expected: Rgb<u8>) -> bool {
    actual.0.iter().zip(expected.0).all(|(a, e)| a.abs_diff(e) < 25)
}

#[test]
fn every_format_is_kept_in_three_widths() {
    for format in [ImageFormat::Jpeg, ImageFormat::Png, ImageFormat::WebP] {
        let sizes = resize(&file(two_colors(2000, 1000), format)).unwrap();

        for (size, width) in sizes.iter().zip(WIDTHS) {
            let picture = open(size).to_rgb8();
            assert_eq!(picture.dimensions(), (width, width / 2), "{format:?}");
            assert!(is_near(*picture.get_pixel(width / 4, 50), RED), "{format:?}");
            assert!(is_near(*picture.get_pixel(width * 3 / 4, 50), BLUE), "{format:?}");
        }
    }
}

#[test]
fn an_image_never_grows() {
    let sizes = resize(&file(two_colors(500, 10), ImageFormat::Png)).unwrap();

    assert_eq!(sizes.map(|size| open(&size).width()), [320, 500, 500]);
}

#[test]
fn a_very_wide_image_keeps_at_least_one_row() {
    let sizes = resize(&file(two_colors(4000, 1), ImageFormat::Png)).unwrap();

    assert_eq!(sizes.map(|size| open(&size).height()), [1, 1, 1]);
}

#[test]
fn see_through_parts_stay_see_through() {
    let sizes = resize(&file(RgbaImage::from_pixel(400, 400, Rgba([220, 30, 30, 0])), ImageFormat::Png)).unwrap();

    assert_eq!(open(&sizes[0]).to_rgba8().get_pixel(100, 100)[3], 0);
}

#[test]
fn unusual_colors_are_accepted() {
    let picture = DynamicImage::from(two_colors(400, 200));

    for picture in [picture.to_luma8().into(), picture.to_luma_alpha8().into(), DynamicImage::from(picture.to_rgba16())]
    {
        let color = picture.color();
        assert!(resize(&file(picture, ImageFormat::Png)).is_ok(), "{color:?}");
    }
}

/// A phone stores the photo as the sensor saw it, and how to turn it in the EXIF data. With that data gone, the pixels
/// themselves have to be turned.
#[test]
fn a_photo_is_turned_and_loses_its_hidden_data() {
    let mut exif = b"II*\0\x08\0\0\0\x02\0".to_vec();
    exif.extend(b"\x12\x01\x03\0\x01\0\0\0\x06\0\0\0"); // Orientation 6: turn 90 degrees clockwise.
    exif.extend(b"\x0e\x01\x02\0\x0c\0\0\0\x26\0\0\0\0\0\0\0Secret spot\0"); // ImageDescription
    let mut photo = Vec::new();
    let mut encoder = JpegEncoder::new(&mut photo);
    encoder.set_exif_metadata(exif).unwrap();
    encoder.write_image(&two_colors(2000, 1000), 2000, 1000, ExtendedColorType::Rgb8).unwrap();
    assert!(contains(&photo, b"Secret spot"));

    let sizes = resize(&photo).unwrap();

    for (size, width) in sizes.iter().zip([320, 800, 1000]) {
        let picture = open(size).to_rgb8();
        assert_eq!(picture.dimensions(), (width, width * 2));
        assert!(is_near(*picture.get_pixel(50, width / 2), RED), "the left half is on top now");
        assert!(is_near(*picture.get_pixel(50, width * 3 / 2), BLUE));
        assert!(!contains(size, b"Secret spot") && !contains(size, b"EXIF"));
    }
}

fn contains(file: &[u8], part: &[u8]) -> bool {
    file.windows(part.len()).any(|window| window == part)
}

#[test]
fn anything_but_the_three_formats_is_refused() {
    let png = file(two_colors(100, 100), ImageFormat::Png);

    assert_eq!(resize(b"Just some text."), Err(Refusal::NotAnImage));
    assert_eq!(resize(b""), Err(Refusal::NotAnImage));
    assert_eq!(resize(b"GIF89a\x01\0\x01\0\0\0\0;"), Err(Refusal::NotAnImage));
    assert_eq!(resize(&png[..png.len() / 2]), Err(Refusal::NotAnImage), "cut off");
}

#[test]
fn an_image_that_is_huge_once_unpacked_is_refused() {
    // 50 megapixels, and 18 megapixels of 16 bits per color: few bytes as files.
    let huge = flat_png(10_000, 5_000, ExtendedColorType::L8, 1);
    let deep = flat_png(6_000, 3_000, ExtendedColorType::Rgba16, 8);
    assert!(huge.len() < 1_000_000 && deep.len() < 2_000_000);

    assert_eq!(resize(&huge), Err(Refusal::TooManyPixels));
    assert_eq!(resize(&deep), Err(Refusal::TooManyPixels));
    assert_eq!(
        resize(&flat_png(1, 20_000, ExtendedColorType::L8, 1)),
        Err(Refusal::TooManyPixels),
        "too long for WebP"
    );
}

fn flat_png(width: u32, height: u32, color: ExtendedColorType, bytes_per_pixel: usize) -> Vec<u8> {
    let mut file = Vec::new();
    let pixels = vec![0; width as usize * height as usize * bytes_per_pixel];
    PngEncoder::new(&mut file).write_image(&pixels, width, height, color).unwrap();
    file
}
