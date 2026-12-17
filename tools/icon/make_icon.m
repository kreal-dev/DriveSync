// Draws the app icon as vectors — an arrow into an external drive on a rounded tile, in JuiceDownloader's gradient —
// and writes what each system wants, like JuiceDownloader's tool:
//   macOS    the tile on Apple's grid (margin and shadow): Resources/AppIcon.icns, and docs/logo.png for the README
//   Windows  the tile filling the canvas: src/DriveSync/Assets/app.ico (16 to 256 px)
//   Linux    the same at 512 px: LinuxApp/Assets/icon.png; logo.png beside each, for the title bar
//
//   clang -fobjc-arc -framework Cocoa tools/icon/make_icon.m -o /tmp/make_icon && /tmp/make_icon <repo>
//
// Xcode's Icon Composer (Liquid Glass) needs Xcode and macOS 26; this needs neither, like JuiceDownloader's.
#import <Cocoa/Cocoa.h>

static CGColorRef Hex(unsigned v, CGFloat a) {
    return CGColorCreateSRGB(((v >> 16) & 255) / 255.0, ((v >> 8) & 255) / 255.0, (v & 255) / 255.0, a);
}

static void FillPath(CGContextRef c, CGPathRef path, unsigned color, CGFloat alpha) {
    CGColorRef col = Hex(color, alpha);
    CGContextAddPath(c, path);
    CGContextSetFillColorWithColor(c, col);
    CGContextFillPath(c);
    CGColorRelease(col);
}

/// `apple`: Apple's grid, the tile 824 of 1024 with a shadow; otherwise the tile fills the canvas (Windows, Linux).
static NSData *Render(int px, BOOL apple) {
    CGColorSpaceRef space = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
    CGContextRef c = CGBitmapContextCreate(NULL, px, px, 8, 0, space, kCGImageAlphaPremultipliedLast);
    CGContextTranslateCTM(c, 0, px);
    CGContextScaleCTM(c, 1, -1);  // y down, in a 1024 grid below
    const CGFloat k = px / 1024.0;
    BOOL small = px < 64;

    // Apple's grid: the tile is 824 of 1024, 100 from each side, with a soft shadow below. Elsewhere it fills the
    // canvas and the glyph is drawn in a 824 box scaled up to it.
    CGFloat in = apple ? 100 : 0, side = 1024 - 2 * in;
    CGRect tile = CGRectMake(in * k, in * k, side * k, side * k);
    CGPathRef shape = CGPathCreateWithRoundedRect(tile, side * k * 0.2237, side * k * 0.2237, NULL);
    CGContextSaveGState(c);
    CGColorRef shadow = Hex(0x000000, apple ? 0.35 : 0);
    CGContextSetShadowWithColor(c, CGSizeMake(0, -px * 0.012), px * 0.02, shadow);
    CGColorRelease(shadow);
    FillPath(c, shape, 0x20223A, 1);
    CGContextRestoreGState(c);

    CGContextSaveGState(c);
    CGContextAddPath(c, shape);
    CGContextClip(c);
    CGColorRef a = Hex(0x8B7BFF, 1), m = Hex(0x5B8CFF, 1), b = Hex(0x25C7F0, 1);
    const void *colors[] = { a, m, b };
    CFArrayRef list = CFArrayCreate(NULL, colors, 3, &kCFTypeArrayCallBacks);
    CGFloat stops[] = { 0, 0.55, 1 };
    CGGradientRef g = CGGradientCreateWithColors(space, list, stops);
    CGContextDrawLinearGradient(c, g, CGPointMake(in * k, in * k), CGPointMake((in + side) * k, (in + side) * k), 0);
    // A soft light from the top, like the in-app tiles.
    CGColorRef hi = Hex(0xFFFFFF, 0.22), lo = Hex(0xFFFFFF, 0);
    const void *glow[] = { hi, lo };
    CFArrayRef glowList = CFArrayCreate(NULL, glow, 2, &kCFTypeArrayCallBacks);
    CGGradientRef gg = CGGradientCreateWithColors(space, glowList, NULL);
    CGContextDrawLinearGradient(c, gg, CGPointMake(0, in * k), CGPointMake(0, (in + 420) * k), 0);
    CGContextRestoreGState(c);

    if (!apple) {
        // The glyph was laid out for the 824 tile at 100: stretch that box over the whole canvas.
        CGContextTranslateCTM(c, -100 * k * 1024 / 824, -100 * k * 1024 / 824);
        CGContextScaleCTM(c, 1024.0 / 824, 1024.0 / 824);
    }
    // The drive: a white slab with a slot and a light.
    CGFloat dx = 232, dy = small ? 560 : 590, dw = 560, dh = small ? 250 : 220;
    CGPathRef drive = CGPathCreateWithRoundedRect(CGRectMake(dx * k, dy * k, dw * k, dh * k), 64 * k, 64 * k, NULL);
    CGContextSaveGState(c);
    CGColorRef dshadow = Hex(0x1B1650, 0.35);
    CGContextSetShadowWithColor(c, CGSizeMake(0, -10 * k), 24 * k, dshadow);
    CGColorRelease(dshadow);
    FillPath(c, drive, 0xFFFFFF, 1);
    CGContextRestoreGState(c);
    if (!small) {
        CGPathRef slot = CGPathCreateWithRoundedRect(CGRectMake((dx + 70) * k, (dy + dh / 2 - 14) * k, 250 * k, 28 * k), 14 * k, 14 * k, NULL);
        FillPath(c, slot, 0x6A5AF9, 0.28);
        CGPathRelease(slot);
    }
    CGPathRef led = CGPathCreateWithEllipseInRect(CGRectMake((dx + dw - 120) * k, (dy + dh / 2 - 26) * k, 52 * k, 52 * k), NULL);
    FillPath(c, led, 0x10B981, 1);
    CGPathRelease(led);

    // The arrow down into it.
    CGFloat cx = 512, top = small ? 190 : 200, headTop = small ? 330 : 350, tip = small ? 520 : 540;
    CGFloat shaft = small ? 64 : 52, head = small ? 150 : 135;
    CGMutablePathRef arrow = CGPathCreateMutable();
    CGPathAddRoundedRect(arrow, NULL, CGRectMake((cx - shaft) * k, top * k, shaft * 2 * k, (headTop - top + 40) * k), shaft * k * 0.6, shaft * k * 0.6);
    CGPathMoveToPoint(arrow, NULL, (cx - head) * k, headTop * k);
    CGPathAddLineToPoint(arrow, NULL, (cx + head) * k, headTop * k);
    CGPathAddLineToPoint(arrow, NULL, cx * k, tip * k);
    CGPathCloseSubpath(arrow);
    FillPath(c, arrow, 0xFFFFFF, 1);

    CGImageRef image = CGBitmapContextCreateImage(c);
    NSBitmapImageRep *rep = [[NSBitmapImageRep alloc] initWithCGImage:image];
    NSData *png = [rep representationUsingType:NSBitmapImageFileTypePNG properties:@{}];
    CGImageRelease(image);
    CGPathRelease(arrow);
    CGPathRelease(drive);
    CGPathRelease(shape);
    CGGradientRelease(g);
    CGGradientRelease(gg);
    CFRelease(list);
    CFRelease(glowList);
    CGColorRelease(a); CGColorRelease(m); CGColorRelease(b); CGColorRelease(hi); CGColorRelease(lo);
    CGContextRelease(c);
    CGColorSpaceRelease(space);
    return png;
}

static void WriteIco(NSString *path, NSArray<NSNumber *> *sizes) {
    NSMutableData *head = [NSMutableData data], *body = [NSMutableData data];
    uint16_t h[3] = { 0, CFSwapInt16HostToLittle(1), CFSwapInt16HostToLittle((uint16_t)sizes.count) };
    [head appendBytes:h length:6];
    uint32_t offset = 6 + 16 * (uint32_t)sizes.count;
    for (NSNumber *n in sizes) {
        int px = n.intValue;
        NSData *png = Render(px, NO);
        uint8_t w = px >= 256 ? 0 : (uint8_t)px;
        uint8_t e[4] = { w, w, 0, 0 };
        uint16_t f[2] = { CFSwapInt16HostToLittle(1), CFSwapInt16HostToLittle(32) };
        uint32_t size = CFSwapInt32HostToLittle((uint32_t)png.length), at = CFSwapInt32HostToLittle(offset + (uint32_t)body.length);
        [head appendBytes:e length:4]; [head appendBytes:f length:4]; [head appendBytes:&size length:4]; [head appendBytes:&at length:4];
        [body appendData:png];
    }
    [head appendData:body];
    [head writeToFile:path atomically:YES];
}

int main(int argc, const char **argv) {
    @autoreleasepool {
        NSString *root = [NSString stringWithUTF8String:argc > 1 ? argv[1] : "."];
        NSFileManager *fm = NSFileManager.defaultManager;
        NSString *iconset = [NSTemporaryDirectory() stringByAppendingPathComponent:@"DriveSync.iconset"];
        [fm removeItemAtPath:iconset error:nil];
        [fm createDirectoryAtPath:iconset withIntermediateDirectories:YES attributes:nil error:nil];
        for (NSNumber *n in @[ @16, @32, @128, @256, @512 ]) {
            int p = n.intValue;
            [Render(p, YES) writeToFile:[iconset stringByAppendingFormat:@"/icon_%dx%d.png", p, p] atomically:YES];
            [Render(p * 2, YES) writeToFile:[iconset stringByAppendingFormat:@"/icon_%dx%d@2x.png", p, p] atomically:YES];
        }
        NSTask *task = [NSTask launchedTaskWithLaunchPath:@"/usr/bin/iconutil"
                                                arguments:@[ @"-c", @"icns", iconset, @"-o", [root stringByAppendingPathComponent:@"Resources/AppIcon.icns"] ]];
        [task waitUntilExit];
        [Render(256, YES) writeToFile:[root stringByAppendingPathComponent:@"docs/logo.png"] atomically:YES];
        [Render(32, YES) writeToFile:[NSTemporaryDirectory() stringByAppendingPathComponent:@"DriveSync-32.png"] atomically:YES];
        [Render(16, YES) writeToFile:[NSTemporaryDirectory() stringByAppendingPathComponent:@"DriveSync-16.png"] atomically:YES];
        [fm removeItemAtPath:iconset error:nil];
        for (NSString *dir in @[ @"src/DriveSync/Assets", @"LinuxApp/Assets" ])
            [fm createDirectoryAtPath:[root stringByAppendingPathComponent:dir] withIntermediateDirectories:YES attributes:nil error:nil];
        WriteIco([root stringByAppendingPathComponent:@"src/DriveSync/Assets/app.ico"], @[ @16, @20, @24, @32, @40, @48, @64, @128, @256 ]);
        [Render(512, NO) writeToFile:[root stringByAppendingPathComponent:@"LinuxApp/Assets/icon.png"] atomically:YES];
        NSData *logo = Render(128, NO);
        [logo writeToFile:[root stringByAppendingPathComponent:@"src/DriveSync/Assets/logo.png"] atomically:YES];
        [logo writeToFile:[root stringByAppendingPathComponent:@"LinuxApp/Assets/logo.png"] atomically:YES];
        printf("AppIcon.icns, docs/logo.png, app.ico, icon.png (status %d)\n", task.terminationStatus);
    }
    return 0;
}
