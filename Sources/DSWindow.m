#import "DSWindow.h"
#import "CCControls.h"
#import <dlfcn.h>
#import <UniformTypeIdentifiers/UniformTypeIdentifiers.h>



static DSModel *M(void) { return DSModel.shared; }

static CCLabel *H1(NSString *text) { return [CCLabel text:text size:28 weight:NSFontWeightSemibold role:CCRoleText]; }
static CCLabel *H2(NSString *text) { return [CCLabel text:text size:18 weight:NSFontWeightSemibold role:CCRoleText]; }
static CCLabel *Muted(NSString *text, CGFloat size) { return [CCLabel text:text size:size weight:NSFontWeightRegular role:CCRoleMuted]; }
static CCLabel *Caption(NSString *text) { return [CCLabel text:text size:11.5 weight:NSFontWeightRegular role:CCRoleFaint]; }

static void Stretch(NSStackView *stack, NSView *child) {
    [child.widthAnchor constraintEqualToAnchor:stack.widthAnchor].active = YES;
    [child setContentHuggingPriority:1 forOrientation:NSLayoutConstraintOrientationHorizontal];
}

static CCCard *Card(NSView *content, NSEdgeInsets padding) {
    CCCard *card = [CCCard card];
    [card addSubview:content];
    CCPin(content, card, padding);
    return card;
}

/// A path at the right of a settings row: one line, cut in the middle.
static CCLabel *PathLabel(void) {
    CCLabel *l = [CCLabel text:@"" size:13 weight:NSFontWeightRegular role:CCRoleText];
    l.lineBreakMode = NSLineBreakByTruncatingMiddle;
    l.alignment = NSTextAlignmentRight;
    [l.widthAnchor constraintLessThanOrEqualToConstant:240].active = YES;
    [l setContentCompressionResistancePriority:NSLayoutPriorityDefaultLow forOrientation:NSLayoutConstraintOrientationHorizontal];
    return l;
}

static CCButton *SmallGhost(NSString *title, NSString *symbol) {
    CCButton *b = [CCButton buttonWithStyle:CCButtonGhost title:title symbol:symbol];
    b.padding = NSEdgeInsetsMake(8, 12, 8, 12);
    b.fontSize = 12.5;
    b.symbolSize = 11;
    return b;
}

static NSString *When(NSDate *date) {
    if (!date) return @"";
    NSDateFormatter *f = [NSDateFormatter new];
    f.locale = [NSLocale localeWithLocaleIdentifier:DSRussian() ? @"ru_RU" : @"en_US"];
    NSCalendar *cal = NSCalendar.currentCalendar;
    if ([cal isDateInToday:date]) f.dateFormat = L(@"'сегодня' HH:mm");
    else if ([cal isDateInYesterday:date]) f.dateFormat = L(@"'вчера' HH:mm");
    else f.dateFormat = @"d MMM HH:mm";
    return [f stringFromDate:date];
}

static NSString *FolderSymbol(DSFolder *f) {
    NSDictionary *symbols = @{ @"Desktop": @"menubar.dock.rectangle", @"Documents": @"doc.text", @"Downloads": @"arrow.down.circle",
                               @"Movies": @"film", @"Music": @"music.note", @"Pictures": @"photo", @"AI": @"cpu",
                               @"Scripts": @"terminal", @"video edit": @"scissors" };
    return symbols[f.name] ?: @"folder";
}

static NSString *FolderTitle(DSFolder *f) {
    NSDictionary *names = @{ @"Desktop": L(@"Рабочий стол"), @"Documents": L(@"Документы"), @"Downloads": L(@"Загрузки"),
                             @"Movies": L(@"Фильмы"), @"Music": L(@"Музыка"), @"Pictures": L(@"Изображения"), @"Videos": L(@"Видео") };
    return names[f.name] ?: f.name;
}

// ───────────── ambient background (JuiceDownloader's) ─────────────

@interface DSBackgroundView : NSView <CCLive>
@end

@implementation DSBackgroundView {
    NSArray<CAGradientLayer *> *_blobs;
}

- (instancetype)initWithFrame:(NSRect)frame {
    if ((self = [super initWithFrame:frame])) {
        self.wantsLayer = YES;
        self.layer.masksToBounds = YES;
        NSMutableArray *blobs = [NSMutableArray array];
        for (int i = 0; i < 3; i++) {
            CAGradientLayer *blob = [CAGradientLayer layer];
            blob.type = kCAGradientLayerRadial;
            blob.startPoint = CGPointMake(0.5, 0.5);
            blob.endPoint = CGPointMake(1, 1);
            [self.layer addSublayer:blob];
            [blobs addObject:blob];
        }
        _blobs = blobs;
        [self applyTheme];
    }
    return self;
}

- (BOOL)isFlipped { return YES; }
- (NSView *)hitTest:(NSPoint)point { return nil; }

- (void)applyTheme {
    NSArray *colors = CCTheme.blobColors;
    CCWithoutAnimation(^{
        self.layer.backgroundColor = CCTheme.bg.CGColor;
        for (NSUInteger i = 0; i < 3; i++) {
            NSColor *c = colors[i];
            self->_blobs[i].colors = CCCGColors(@[ c, [c colorWithAlphaComponent:0] ]);
        }
    });
}

- (void)layout {
    [super layout];
    CGFloat w = NSWidth(self.bounds), h = NSHeight(self.bounds);
    BOOL down = CCLayerYDown(self.layer);
    NSArray<NSValue *> *frames = @[
        [NSValue valueWithRect:NSMakeRect(-220, -320, 820, 820)],
        [NSValue valueWithRect:NSMakeRect(w + 200 - 720, -260, 720, 720)],
        [NSValue valueWithRect:NSMakeRect(w - 120 - 640, h + 380 - 640, 640, 640)],
    ];
    CCWithoutAnimation(^{
        for (NSUInteger i = 0; i < 3; i++) {
            NSRect f = frames[i].rectValue;
            if (!down) f.origin.y = h - f.origin.y - f.size.height;
            self->_blobs[i].frame = f;
        }
    });
}

- (void)startDrifting {
    if (!CCMotionEnabled()) return;
    double drift[3][3] = { { 70, 40, 26 }, { -60, 50, 31 }, { 40, -60, 37 } };
    double sign = CCLayerYDown(self.layer) ? 1 : -1;
    for (int i = 0; i < 3; i++) {
        for (int axis = 0; axis < 2; axis++) {
            double distance = drift[i][axis] * (axis == 1 ? sign : 1);
            double seconds = drift[i][2] * (axis == 1 ? 1.3 : 1);
            CAKeyframeAnimation *a = [CAKeyframeAnimation animationWithKeyPath:axis == 0 ? @"transform.translation.x" : @"transform.translation.y"];
            NSMutableArray *values = [NSMutableArray array];
            for (int k = 0; k <= 120; k++) [values addObject:@(distance * CCEaseSine(k / 120.0))];
            a.values = values;
            a.duration = seconds;
            a.autoreverses = YES;
            a.repeatCount = HUGE_VALF;
            [_blobs[i] addAnimation:a forKey:axis == 0 ? @"x" : @"y"];
        }
    }
}

@end

// ───────────── sidebar item (JuiceDownloader's) ─────────────

@interface DSNavItem : NSView <CCLive>
@property (nonatomic) BOOL selected;
@property (nonatomic, copy) void (^onClick)(void);
@end

@implementation DSNavItem {
    CCBox *_box;
    CCIcon *_icon;
    CCLabel *_label;
    NSTrackingArea *_tracking;
    BOOL _hovered;
}

- (instancetype)initWithSymbol:(NSString *)symbol title:(NSString *)title {
    if ((self = [super initWithFrame:NSZeroRect])) {
        self.translatesAutoresizingMaskIntoConstraints = NO;
        CCSize(self, 0, 31);
        _box = [[CCBox alloc] initWithFrame:NSZeroRect];
        _box.radius = 12;
        _icon = [CCIcon symbol:symbol size:17 weight:NSFontWeightRegular role:CCRoleMuted];
        _label = [CCLabel text:title size:14 weight:NSFontWeightMedium role:CCRoleMuted];
        NSStackView *row = CCHStack(@[ _icon, _label ], 14);
        [self addSubview:_box];
        [self addSubview:row];
        CCPin(_box, self, NSEdgeInsetsMake(0, 0, 0, 0));
        [NSLayoutConstraint activateConstraints:@[
            [row.leadingAnchor constraintEqualToAnchor:self.leadingAnchor constant:14],
            [row.centerYAnchor constraintEqualToAnchor:self.centerYAnchor],
            [_icon.widthAnchor constraintEqualToConstant:22],
        ]];
        self.accessibilityElement = YES;
        self.accessibilityRole = NSAccessibilityRadioButtonRole;
        self.accessibilityLabel = title;
        [self applyTheme];
    }
    return self;
}

- (void)setSelected:(BOOL)selected {
    _selected = selected;
    self.accessibilityValue = @(selected);
    [self applyTheme];
}

- (void)applyTheme {
    BOOL selected = self.selected, hovered = _hovered;
    _box.fill = ^NSColor *{ return selected ? CCTheme.accentSoft : hovered ? CCTheme.hover : NSColor.clearColor; };
    _label.role = selected || hovered ? CCRoleText : CCRoleMuted;
    _label.font = CCFont(14, selected ? NSFontWeightSemibold : NSFontWeightMedium);
    _icon.role = selected ? CCRoleAccent : hovered ? CCRoleText : CCRoleMuted;
}

- (void)updateTrackingAreas {
    [super updateTrackingAreas];
    if (_tracking) [self removeTrackingArea:_tracking];
    _tracking = [[NSTrackingArea alloc] initWithRect:NSZeroRect
                                             options:NSTrackingMouseEnteredAndExited | NSTrackingActiveInKeyWindow | NSTrackingInVisibleRect
                                               owner:self userInfo:nil];
    [self addTrackingArea:_tracking];
}
- (void)mouseEntered:(NSEvent *)event { _hovered = YES; [self applyTheme]; }
- (void)mouseExited:(NSEvent *)event { _hovered = NO; [self applyTheme]; }
- (void)mouseDown:(NSEvent *)event {}
- (void)mouseUp:(NSEvent *)event {
    if (NSPointInRect([self convertPoint:event.locationInWindow fromView:nil], self.bounds) && self.onClick) self.onClick();
}
- (BOOL)accessibilityPerformPress {
    if (self.onClick) self.onClick();
    return YES;
}

@end

// ───────────── small pieces ─────────────

@interface DSScrollPage : NSScrollView
@property (nonatomic, readonly) NSView *document;
@end

@implementation DSScrollPage
- (instancetype)initWithFrame:(NSRect)frame {
    if ((self = [super initWithFrame:frame])) {
        self.translatesAutoresizingMaskIntoConstraints = NO;
        self.drawsBackground = NO;
        self.hasVerticalScroller = YES;
        self.autohidesScrollers = YES;
        self.scrollerStyle = NSScrollerStyleOverlay;
        self.borderType = NSNoBorder;
        self.contentView.drawsBackground = NO;
        self.contentView.postsBoundsChangedNotifications = YES;
        _document = CCAuto([CCFlippedView new]);
        self.documentView = _document;
        [NSLayoutConstraint activateConstraints:@[
            [_document.leadingAnchor constraintEqualToAnchor:self.contentView.leadingAnchor],
            [_document.topAnchor constraintEqualToAnchor:self.contentView.topAnchor],
            [_document.widthAnchor constraintEqualToAnchor:self.contentView.widthAnchor],
        ]];
    }
    return self;
}
@end

typedef NS_ENUM(NSInteger, DSTone) { DSToneMuted, DSToneAccent, DSToneSuccess, DSToneWarning, DSToneDanger };

static CCColorBlock ToneColor(DSTone tone) {
    switch (tone) {
        case DSToneAccent: return ^NSColor *{ return CCTheme.accent; };
        case DSToneSuccess: return ^NSColor *{ return CCTheme.success; };
        case DSToneWarning: return ^NSColor *{ return CCTheme.warning; };
        case DSToneDanger: return ^NSColor *{ return CCTheme.danger; };
        default: return ^NSColor *{ return CCTheme.textMuted; };
    }
}
static CCColorBlock ToneSoft(DSTone tone) {
    switch (tone) {
        case DSToneAccent: return ^NSColor *{ return CCTheme.accentSoft; };
        case DSToneSuccess: return ^NSColor *{ return CCTheme.successSoft; };
        case DSToneWarning: return ^NSColor *{ return CCTheme.warningSoft; };
        case DSToneDanger: return ^NSColor *{ return CCTheme.dangerSoft; };
        default: return ^NSColor *{ return CCTheme.inset; };
    }
}

/// A status pill whose text, icon and colour change in place.
@interface DSPill : CCBox
@property (nonatomic, readonly) CCLabel *label;
/// Makes the pill a button (a list behind it); nil makes it plain again.
@property (nonatomic, copy, nullable) void (^onClick)(void);
- (void)setText:(NSString *)text symbol:(NSString *)symbol tone:(DSTone)tone;
@end

@implementation DSPill {
    CCIcon *_icon;
}
- (void)resetCursorRects {
    if (self.onClick) [self addCursorRect:self.bounds cursor:NSCursor.pointingHandCursor];
}
- (void)mouseDown:(NSEvent *)event {
    if (!self.onClick) [super mouseDown:event];
}
- (void)mouseUp:(NSEvent *)event {
    if (self.onClick && NSPointInRect([self convertPoint:event.locationInWindow fromView:nil], self.bounds)) self.onClick();
}
- (BOOL)accessibilityPerformPress {
    if (self.onClick) self.onClick();
    return self.onClick != nil;
}
- (instancetype)initWithFrame:(NSRect)frame {
    if ((self = [super initWithFrame:frame])) {
        self.translatesAutoresizingMaskIntoConstraints = NO;
        self.radius = 999;
        _label = [CCLabel text:@"" size:11 weight:NSFontWeightSemibold role:CCRoleCustom];
        _icon = [CCIcon symbol:@"circle" size:9.5 weight:NSFontWeightSemibold role:CCRoleCustom];
        NSStackView *stack = CCHStack(@[ _icon, _label ], 5);
        [self addSubview:stack];
        CCPin(stack, self, NSEdgeInsetsMake(3, 9, 3, 9));
        [self setContentHuggingPriority:NSLayoutPriorityRequired forOrientation:NSLayoutConstraintOrientationHorizontal];
        [self setContentCompressionResistancePriority:NSLayoutPriorityRequired forOrientation:NSLayoutConstraintOrientationHorizontal];
    }
    return self;
}
- (void)setOnClick:(void (^)(void))onClick {
    _onClick = [onClick copy];
    [self.window invalidateCursorRectsForView:self];
}
- (void)setText:(NSString *)text symbol:(NSString *)symbol tone:(DSTone)tone {
    _label.stringValue = text;
    _icon.symbol = symbol;
    _label.colorBlock = ToneColor(tone);
    _icon.colorBlock = ToneColor(tone);
    self.fill = ToneSoft(tone);
    [self applyTheme];
    [_label applyTheme];
    [_icon applyTheme];
}
@end

/// A one-line text input in the look of the popup field.
@interface DSTextBox : CCBox <NSTextFieldDelegate>
@property (nonatomic, readonly) NSTextField *field;
@property (nonatomic, copy) void (^onCommit)(NSString *text);
@end

@implementation DSTextBox
- (instancetype)initWithFrame:(NSRect)frame {
    if ((self = [super initWithFrame:frame])) {
        self.translatesAutoresizingMaskIntoConstraints = NO;
        self.radius = 10;
        self.strokeWidth = 1;
        self.fill = ^NSColor *{ return CCTheme.input; };
        self.stroke = ^NSColor *{ return CCTheme.inputBorder; };
        CCSize(self, 0, 36);
        [self.widthAnchor constraintGreaterThanOrEqualToConstant:300].active = YES;
        _field = CCAuto([NSTextField new]);
        _field.bezeled = NO;
        _field.drawsBackground = NO;
        _field.focusRingType = NSFocusRingTypeNone;
        _field.font = CCFont(13, NSFontWeightRegular);
        _field.delegate = self;
        _field.cell.scrollable = YES;
        [self addSubview:_field];
        [NSLayoutConstraint activateConstraints:@[
            [_field.leadingAnchor constraintEqualToAnchor:self.leadingAnchor constant:12],
            [_field.trailingAnchor constraintEqualToAnchor:self.trailingAnchor constant:-12],
            [_field.centerYAnchor constraintEqualToAnchor:self.centerYAnchor],
        ]];
        [self applyTheme];
    }
    return self;
}
- (void)applyTheme {
    [super applyTheme];
    _field.textColor = CCTheme.text;
}
- (void)controlTextDidEndEditing:(NSNotification *)obj {
    if (self.onCommit) self.onCommit(_field.stringValue);
}
@end

// ═════════════════════════════ pages ═════════════════════════════

@interface DSPageView : CCFlippedView <CCLive>
@property (nonatomic) BOOL entrancePlayed;
- (void)refresh;
- (void)progress;
/// The page's column inside a scroll view, as wide as the window allows up to 960 pt.
- (NSStackView *)columnIn:(DSScrollPage *)scroll views:(NSArray<NSView *> *)views;
@end

@implementation DSPageView
- (void)refresh {}
- (void)progress {}
- (void)applyLanguage { [self refresh]; }
- (NSStackView *)columnIn:(DSScrollPage *)scroll views:(NSArray<NSView *> *)views {
    NSStackView *page = CCVStack(views, 16);
    NSView *doc = scroll.document;
    [doc addSubview:page];
    [page.trailingAnchor constraintLessThanOrEqualToAnchor:doc.trailingAnchor constant:-32].active = YES;
    NSLayoutConstraint *fill = [page.trailingAnchor constraintEqualToAnchor:doc.trailingAnchor constant:-32];
    fill.priority = NSLayoutPriorityWindowSizeStayPut - 1;
    [NSLayoutConstraint activateConstraints:@[
        [page.topAnchor constraintEqualToAnchor:doc.topAnchor constant:6],
        [page.leadingAnchor constraintEqualToAnchor:doc.leadingAnchor constant:32],
        [page.widthAnchor constraintLessThanOrEqualToConstant:960],
        [doc.bottomAnchor constraintEqualToAnchor:page.bottomAnchor constant:28],
        fill,
    ]];
    return page;
}
@end

// ───────────── a folder row ─────────────

@interface DSFolderRow : CCCard
@property (nonatomic, strong) DSFolder *folder;
/// Presses the row's "Newer on drive" button when it shows (screenshots).
- (BOOL)openNewer;
/// Opens the folder's own settings (screenshots).
- (void)openSettings;
- (void)refresh;
- (void)progress;
@end

@implementation DSFolderRow {
    CCCheck *_check;
    CCIconTile *_tile;
    CCLabel *_title, *_path;
    DSPill *_pill;
    CCButton *_sync, *_remove, *_pull, *_more;
    DSPill *_mode;
    CCSmoothBar *_bar;
    NSLayoutConstraint *_barHeight;
}

- (void)openSettings { [(DSWindowController *)self.window.windowController showFolderSettings:_folder relativeTo:_more]; }

- (instancetype)initWithFolder:(DSFolder *)folder {
    if ((self = [super initWithFrame:NSZeroRect])) {
        self.translatesAutoresizingMaskIntoConstraints = NO;
        self.radius = 16;
        self.fill = ^NSColor *{ return CCTheme.card; };
        self.stroke = ^NSColor *{ return CCTheme.cardBorder; };
        self.strokeWidth = 1;
        _folder = folder;
        __weak DSFolderRow *weak = self;
        _check = [CCCheck new];
        _check.onChange = ^(BOOL checked) { [M() setFolder:weak.folder enabled:checked]; };
        _tile = [CCIconTile tileWithSymbol:FolderSymbol(folder) size:40 radius:12 iconSize:18];
        _tile.fill = ^NSColor *{ return CCTheme.accentSoft; };
        _title = [CCLabel text:FolderTitle(folder) size:14.5 weight:NSFontWeightSemibold role:CCRoleText];
        _path = Caption(@"");
        _path.lineBreakMode = NSLineBreakByTruncatingMiddle;
        [_path setContentCompressionResistancePriority:NSLayoutPriorityDefaultLow forOrientation:NSLayoutConstraintOrientationHorizontal];
        NSStackView *text = CCVStack(@[ _title, _path ], 3);
        text.alignment = NSLayoutAttributeLeading;
        [text setContentCompressionResistancePriority:NSLayoutPriorityDefaultLow forOrientation:NSLayoutConstraintOrientationHorizontal];
        _pill = [DSPill new];
        _sync = [CCButton buttonWithStyle:CCButtonIcon title:nil symbol:@"arrow.triangle.2.circlepath"];
        _sync.symbolSize = 14;
        _sync.toolTip = L(@"Синхронизировать эту папку сейчас");
        _sync.onClick = ^{ [M() syncFolder:weak.folder]; };
        _remove = [CCButton buttonWithStyle:CCButtonIcon title:nil symbol:@"xmark"];
        _remove.symbolSize = 12;
        _remove.toolTip = L(@"Убрать из списка (на диске ничего не удаляется)");
        _remove.onClick = ^{ [M() removeFolder:weak.folder]; };
        _remove.hidden = !folder.custom;
        _pull = [CCButton buttonWithStyle:CCButtonGhost title:@"" symbol:@"arrow.down.to.line"];
        _pull.padding = NSEdgeInsetsMake(5, 10, 5, 10);
        _pull.fontSize = 11.5;
        _pull.symbolSize = 11;
        _pull.toolTip = [NSString stringWithFormat:L(@"Показать файлы, которые на %@ новее, и забрать их на %@"), [M() driveVolume], [M() sourceVolumeOf:folder]];
        _pull.onClick = ^{
            DSFolderRow *s = weak;
            [(DSWindowController *)s.window.windowController showNewerIn:@[ s.folder ] relativeTo:s->_pull];
        };
        _more = [CCButton buttonWithStyle:CCButtonIcon title:nil symbol:@"slider.horizontal.3"];
        _more.symbolSize = 13;
        _more.toolTip = L(@"Выбрать, куда копировать эту папку и как");
        _more.onClick = ^{
            DSFolderRow *s = weak;
            [(DSWindowController *)s.window.windowController showFolderSettings:s.folder relativeTo:s->_more];
        };
        _mode = [DSPill new];
        [_mode setText:L(@"Зеркало") symbol:@"arrow.left.arrow.right" tone:DSToneAccent];
        NSStackView *titleLine = CCHStack(@[ _title, _mode ], 8);
        [text insertArrangedSubview:titleLine atIndex:0];
        [_title removeFromSuperview];
        [titleLine insertArrangedSubview:_title atIndex:0];
        NSStackView *row = CCHStack(@[ _check, _tile, text, CCSpacer(), _pull, _pill, _sync, _more, _remove ], 12);
        [row setCustomSpacing:14 afterView:_check];
        _bar = [CCSmoothBar new];
        _bar.duration = 300;
        _bar.fillGradient = ^NSArray<NSColor *> *{ return CCTheme.accentGradient; };
        _barHeight = [_bar.heightAnchor constraintEqualToConstant:0];
        _barHeight.active = YES;
        NSStackView *stack = CCVStack(@[ row, _bar ], 10);
        Stretch(stack, row);
        Stretch(stack, _bar);
        [self addSubview:stack];
        CCPin(stack, self, NSEdgeInsetsMake(12, 16, 12, 16));
        [self refresh];
    }
    return self;
}

- (void)refresh {
    DSFolder *f = self.folder;
    DSModel *m = M();
    BOOL exists = [NSFileManager.defaultManager fileExistsAtPath:f.path];
    // Added by hand, or gone from this computer: it can leave the list.
    _remove.hidden = !(f.custom || !exists);
    BOOL onDrive = [m existsOnDrive:f];
    BOOL driveThere = [m.settings destinationAvailable];
    [_check setChecked:f.enabled animated:NO];
    NSString *dest = [m.settings destinationFor:f];
    _path.stringValue = [NSString stringWithFormat:@"%@  →  %@", DSAbbreviate(f.path), dest];
    BOOL current = m.currentFolder == f;
    _sync.enabled = f.enabled && driveThere && !current;
    _sync.hidden = !f.enabled;
    _mode.hidden = !f.mirror;
    if (f.mirror) {
        NSString *here = [m sourceVolumeOf:f], *drive = [m driveVolume];
        [_mode setText:[NSString stringWithFormat:L(@"Зеркало: %@ → %@"), f.mirrorFromDrive ? drive : here, f.mirrorFromDrive ? here : drive]
                symbol:@"arrow.left.arrow.right" tone:DSToneAccent];
    }
    self.layer.opacity = f.enabled ? 1 : 0.62;

    _pull.hidden = !(f.enabled && driveThere && f.driveNewerCount > 0) || current;
    _pull.title = [NSString stringWithFormat:L(@"Новее на диске: %@ · %@"), CCFormatCount(f.driveNewerCount), DSFormatBytes(f.driveNewerBytes)];
    _pill.onClick = nil;
    _pill.toolTip = nil;
    if (!exists) [_pill setText:[NSString stringWithFormat:L(@"Нет на %@"), [m sourceVolumeOf:f]] symbol:@"questionmark" tone:DSToneDanger];
    else if (current && m.pulling) [_pill setText:L(@"Забираю с диска") symbol:@"arrow.down.to.line" tone:DSToneAccent];
    else if (current) [_pill setText:L(@"Копируется") symbol:@"arrow.triangle.2.circlepath" tone:DSToneAccent];
    else if (f.enabled && [m.queuedPaths containsObject:f.path]) [_pill setText:L(@"В очереди") symbol:@"clock" tone:DSToneAccent];
    else if (!driveThere) [_pill setText:L(@"Диск не подключён") symbol:@"externaldrive.badge.xmark" tone:DSToneMuted];
    else if (f.enabled && f.lastErrors > 0) {
        [_pill setText:[NSString stringWithFormat:L(@"Ошибок: %lld"), f.lastErrors] symbol:@"exclamationmark.triangle" tone:DSToneDanger];
        __weak DSFolderRow *weak = self;
        _pill.toolTip = L(@"Показать, что не скопировалось");
        _pill.onClick = ^{
            DSFolderRow *s = weak;
            [(DSWindowController *)s.window.windowController showErrorsIn:s.folder relativeTo:s->_pill];
        };
    }
    else if (f.enabled && f.lastSync && onDrive) [_pill setText:[L(@"Обновлено ") stringByAppendingString:When(f.lastSync)] symbol:@"checkmark" tone:DSToneSuccess];
    else if (!onDrive) [_pill setText:L(@"Нет на диске") symbol:f.enabled ? @"exclamationmark.circle" : @"externaldrive" tone:f.enabled ? DSToneWarning : DSToneMuted];
    else if (f.enabled) [_pill setText:L(@"Ждёт синхронизации") symbol:@"clock" tone:DSToneMuted];
    else [_pill setText:L(@"Есть на диске") symbol:@"externaldrive" tone:DSToneMuted];
    _barHeight.constant = current ? 4 : 0;
    [self progress];
}

- (BOOL)openNewer {
    if (_pull.hidden || !_pull.onClick) return NO;
    _pull.onClick();
    return YES;
}

- (void)progress {
    DSModel *m = M();
    if (m.currentFolder != self.folder) return;
    double v = m.totalBytes > 0 ? (double)m.doneBytes / (double)m.totalBytes : 0;
    [_bar setValue:v animated:YES];
    if (m.totalBytes > 0)
        [_pill setText:[NSString stringWithFormat:L(@"%.0f%% · %@ из %@"), v * 100, DSFormatBytes(m.doneBytes), DSFormatBytes(m.totalBytes)]
                symbol:@"arrow.triangle.2.circlepath" tone:DSToneAccent];
}

@end

// ───────────── Folders ─────────────

@interface DSFoldersPage : DSPageView
- (void)openNewerForCapture;
- (void)openFolderSettingsForCapture:(NSString *)name;
@end

@implementation DSFoldersPage {
    NSStackView *_column, *_rows;
    CCLabel *_driveName, *_driveDetail;
    DSPill *_drivePill;
    CCSegmentBar *_driveBar;
    CCLabel *_empty, *_newerNote, *_subtitle, *_setupText;
    CCCard *_setupCard;
    CCButton *_startButton;
    NSStackView *_newerLine;
    CCButton *_change, *_showNewer;
    CCCard *_addRow;
    NSArray<DSFolderRow *> *_rowViews;
    NSString *_rowsKey;
}

- (instancetype)initWithFrame:(NSRect)frame {
    if ((self = [super initWithFrame:frame])) [self build];
    return self;
}

- (void)build {
    DSScrollPage *scroll = [DSScrollPage new];
    [self addSubview:scroll];
    CCPin(scroll, self, NSEdgeInsetsMake(0, 0, 0, 0));

    CCLabel *title = H1(L(@"Папки"));
    CCLabel *subtitle = Muted(@"", 13.5);
    _subtitle = subtitle;
    subtitle.wraps = YES;

    // ── the drive ──
    CCIconTile *driveTile = [CCIconTile tileWithSymbol:@"externaldrive.fill" size:52 radius:16 iconSize:24];
    driveTile.gradient = ^NSArray<NSColor *> *{ return CCTheme.accentGradient; };
    driveTile.icon.role = CCRoleOnAccent;
    _driveName = [CCLabel text:@"" size:17 weight:NSFontWeightSemibold role:CCRoleText];
    _driveDetail = Muted(@"", 12.5);
    _drivePill = [DSPill new];
    NSStackView *nameLine = CCHStack(@[ _driveName, _drivePill ], 10);
    NSStackView *driveText = CCVStack(@[ nameLine, _driveDetail ], 4);
    driveText.alignment = NSLayoutAttributeLeading;
    _change = [CCButton buttonWithStyle:CCButtonGhost title:L(@"Сменить диск") symbol:@"chevron.down"];
    _change.padding = NSEdgeInsetsMake(8, 12, 8, 12);
    _change.fontSize = 12.5;
    __weak DSFoldersPage *weak = self;
    __weak CCButton *weakChange = _change;
    _change.onClick = ^{ [(DSWindowController *)weak.window.windowController showDriveMenuFrom:weakChange]; };
    NSStackView *driveTop = CCHStack(@[ driveTile, driveText, CCSpacer(), _change ], 16);
    _driveBar = CCAuto([CCSegmentBar new]);
    CCSize(_driveBar, 0, 8);
    _newerNote = [CCLabel text:@"" size:12.5 weight:NSFontWeightMedium role:CCRoleWarning];
    _newerNote.wraps = YES;
    [_newerNote setContentCompressionResistancePriority:NSLayoutPriorityDefaultLow forOrientation:NSLayoutConstraintOrientationHorizontal];
    CCIcon *newerIcon = [CCIcon symbol:@"exclamationmark.circle" size:13 weight:NSFontWeightMedium role:CCRoleWarning];
    CCButton *showNewer = [CCButton buttonWithStyle:CCButtonGhost title:L(@"Показать файлы") symbol:nil];
    showNewer.padding = NSEdgeInsetsMake(5, 10, 5, 10);
    showNewer.fontSize = 12;
    __weak CCButton *weakShow = showNewer;
    showNewer.onClick = ^{
        NSMutableArray *folders = [NSMutableArray array];
        for (DSFolder *f in M().settings.folders)
            if (f.enabled && f.driveNewerCount > 0) [folders addObject:f];
        [(DSWindowController *)weak.window.windowController showNewerIn:folders relativeTo:weakShow];
    };
    _showNewer = showNewer;
    _newerLine = CCHStack(@[ newerIcon, _newerNote, CCSpacer(), showNewer ], 8);
    NSStackView *driveStack = CCVStack(@[ driveTop, _driveBar, _newerLine ], 14);
    Stretch(driveStack, driveTop);
    Stretch(driveStack, _driveBar);
    Stretch(driveStack, _newerLine);
    CCCard *driveCard = Card(driveStack, NSEdgeInsetsMake(18, 20, 18, 20));
    driveCard.radius = 18;

    // ── the folders ──
    CCLabel *listTitle = H2(L(@"Что копировать"));
    CCLabel *listHint = Muted(L(@"У каждой папки можно выбрать своё место на диске и режим — кнопкой настроек в её строке."), 12.5);
    listHint.wraps = YES;
    NSStackView *listHead = CCVStack(@[ listTitle, listHint ], 4);
    listHead.alignment = NSLayoutAttributeLeading;
    Stretch(listHead, listHint);
    _rows = CCVStack(@[], 10);
    // The last line of the list: where the next folder goes.
    CCIcon *plus = [CCIcon symbol:@"plus.circle" size:16 weight:NSFontWeightMedium role:CCRoleAccent];
    CCLabel *addLabel = [CCLabel text:L(@"Добавить папку…") size:13.5 weight:NSFontWeightSemibold role:CCRoleAccent];
    CCLabel *addHint = Caption(L(@"Любая папка с компьютера, например из Library/Application Support"));
    NSStackView *addLine = CCHStack(@[ plus, addLabel, addHint, CCSpacer() ], 10);
    _addRow = [CCCard card];
    _addRow.radius = 16;
    _addRow.hoverable = YES;
    _addRow.fill = ^NSColor *{ return CCTheme.inset; };
    _addRow.stroke = ^NSColor *{ return CCTheme.cardBorder; };
    [_addRow addSubview:addLine];
    CCPin(addLine, _addRow, NSEdgeInsetsMake(14, 18, 14, 18));
    _addRow.toolTip = L(@"Добавить в список папку с компьютера (⌘O)");
    _addRow.onClick = ^{ [(DSWindowController *)weak.window.windowController chooseFolderToAdd]; };
    _empty = Muted(L(@"В папке-источнике нет папок. Добавьте нужную строкой «Добавить папку…» ниже."), 13);
    _empty.hidden = YES;

    // First launch: a line that says nothing is copied yet, with the button that starts it.
    CCIcon *setupIcon = [CCIcon symbol:@"hand.raised" size:15 weight:NSFontWeightMedium role:CCRoleAccent];
    _setupText = [CCLabel text:@"" size:13 weight:NSFontWeightMedium role:CCRoleText];
    _setupText.wraps = YES;
    [_setupText setContentCompressionResistancePriority:NSLayoutPriorityDefaultLow forOrientation:NSLayoutConstraintOrientationHorizontal];
    CCButton *start = [CCButton buttonWithStyle:CCButtonPrimary title:L(@"Начать синхронизацию") symbol:@"play.fill"];
    start.padding = NSEdgeInsetsMake(8, 14, 8, 14);
    start.fontSize = 12.5;
    start.onClick = ^{ [M() syncAll]; };
    _startButton = start;
    NSStackView *setupLine = CCHStack(@[ setupIcon, _setupText, start ], 12);
    setupLine.alignment = NSLayoutAttributeCenterY;
    _setupCard = Card(setupLine, NSEdgeInsetsMake(14, 18, 14, 18));
    _setupCard.radius = 16;
    _setupCard.stroke = ^NSColor *{ return CCTheme.accent; };
    _column = [self columnIn:scroll views:@[ title, subtitle, _setupCard, driveCard, listHead, _rows, _addRow, _empty ]];
    [_column setCustomSpacing:16 afterView:_setupCard];
    Stretch(_column, _setupCard);
    [_column setCustomSpacing:6 afterView:title];
    [_column setCustomSpacing:20 afterView:subtitle];
    [_column setCustomSpacing:28 afterView:driveCard];
    [_column setCustomSpacing:10 afterView:_rows];
    for (NSView *v in @[ subtitle, driveCard, listHead, _rows, _addRow ]) Stretch(_column, v);
}

- (void)refresh {
    DSModel *m = M();
    NSString *home = [m homeVolume], *drive = [m driveVolume];
    NSInteger ticked = 0;
    for (DSFolder *f in m.settings.folders) ticked += f.enabled;
    _setupCard.hidden = m.settings.ready;
    _setupText.stringValue = !m.settings.destinationAvailable
        ? L(@"Ещё ничего не копируется. Выберите диск, отметьте папки, у каждой можно выбрать место и режим, затем нажмите «Начать синхронизацию».")
        : L(@"Ещё ничего не копируется. Отметьте папки, у каждой можно выбрать место и режим, затем нажмите «Начать синхронизацию».");
    _startButton.enabled = m.settings.destinationAvailable && ticked > 0;
    _subtitle.stringValue = [NSString stringWithFormat:L(@"Отмеченные папки копируются с %@ на %@: новые и изменённые файлы. На %@ ничего не удаляется, кроме папок в режиме «Зеркало»."), home, drive, drive];
    BOOL chosen = m.settings.destinationRoot.length > 0;
    _change.style = chosen ? CCButtonGhost : CCButtonPrimary;
    _change.title = chosen ? L(@"Сменить диск") : L(@"Выбрать диск…");
    _change.symbol = chosen ? @"chevron.down" : nil;
    NSString *name = nil;
    long long freeBytes = 0, total = 0;
    if ([m driveName:&name free:&freeBytes total:&total]) {
        _driveName.stringValue = name;
        _driveDetail.stringValue = [NSString stringWithFormat:L(@"%@  ·  свободно %@ из %@"), m.settings.destinationRoot, DSFormatBytes(freeBytes), DSFormatBytes(total)];
        [_drivePill setText:L(@"Подключён") symbol:@"checkmark" tone:DSToneSuccess];
        _driveBar.capacity = (double)total;
        [_driveBar setWeights:@[ @((double)(total - freeBytes)) ] colors:@[ CCTheme.accent ]];
        _driveBar.hidden = NO;
        long long newer = m.driveNewerTotal;
        _newerLine.hidden = newer == 0;
        _newerNote.stringValue = [NSString stringWithFormat:L(@"На %@ есть файлы, которых нет на %@ или они там новее: %@. Сами они не копируются."),
                                  [m driveVolume], [m homeVolume], CCFormatCount(newer)];
    } else if (!m.settings.destinationRoot.length) {
        _newerLine.hidden = YES;
        _driveName.stringValue = L(@"Диск не выбран");
        _driveDetail.stringValue = L(@"Нажмите «Выбрать диск…» и выберите папку на внешнем диске");
        [_drivePill setText:L(@"Не выбран") symbol:@"questionmark" tone:DSToneWarning];
        _driveBar.hidden = YES;
    } else {
        _newerLine.hidden = YES;
        _driveName.stringValue = m.settings.destinationRoot.lastPathComponent;
        _driveDetail.stringValue = [NSString stringWithFormat:L(@"%@ — подключите диск, и отмеченные папки обновятся сами"), m.settings.destinationRoot];
        [_drivePill setText:L(@"Не подключён") symbol:@"xmark" tone:DSToneWarning];
        _driveBar.hidden = YES;
    }

    NSMutableArray *paths = [NSMutableArray array];
    for (DSFolder *f in m.settings.folders) [paths addObject:f.path];
    NSString *key = [paths componentsJoinedByString:@"\n"];
    if (![key isEqualToString:_rowsKey]) {
        _rowsKey = key;
        for (NSView *v in _rows.arrangedSubviews.copy) [v removeFromSuperview];
        NSMutableArray *rows = [NSMutableArray array];
        for (DSFolder *f in m.settings.folders) {
            DSFolderRow *row = [[DSFolderRow alloc] initWithFolder:f];
            [_rows addArrangedSubview:row];
            Stretch(_rows, row);
            [rows addObject:row];
        }
        _rowViews = rows;
    }
    for (DSFolderRow *row in _rowViews) [row refresh];
    _empty.hidden = _rowViews.count > 0;
}

- (void)progress {
    for (DSFolderRow *row in _rowViews) [row progress];
}

- (void)centerRow:(DSFolderRow *)row {
    // In sight, where it would be: a popover from a row near the edge reaches past the window, as it does in use.
    [row scrollRectToVisible:NSInsetRect(row.bounds, 0, -12)];
}

- (void)openFolderSettingsForCapture:(NSString *)name {
    for (DSFolderRow *row in _rowViews) {
        if (![row.folder.name isEqualToString:name]) continue;
        [self centerRow:row];
        dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(0.5 * NSEC_PER_SEC)), dispatch_get_main_queue(), ^{ [row openSettings]; });
        return;
    }
}

- (void)openNewerForCapture {
    for (DSFolderRow *row in _rowViews) {
        if (!row.folder.enabled || row.folder.driveNewerCount == 0 || row.folder.mirror) continue;
        [self centerRow:row];
        dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(0.5 * NSEC_PER_SEC)), dispatch_get_main_queue(), ^{ [row openNewer]; });
        return;
    }
}

@end

// ───────────── Log ─────────────

@interface DSLogPage : DSPageView
@end

@implementation DSLogPage {
    NSStackView *_lines;
    CCLabel *_empty;
    NSUInteger _shownCount;
    DSLogLine *_shownFirst;
}

- (instancetype)initWithFrame:(NSRect)frame {
    if ((self = [super initWithFrame:frame])) [self build];
    return self;
}

- (void)build {
    DSScrollPage *scroll = [DSScrollPage new];
    [self addSubview:scroll];
    CCPin(scroll, self, NSEdgeInsetsMake(0, 0, 0, 0));
    CCLabel *title = H1(L(@"Журнал"));
    CCButton *clear = [CCButton buttonWithStyle:CCButtonGhost title:L(@"Очистить журнал") symbol:@"trash"];
    clear.padding = NSEdgeInsetsMake(7, 12, 7, 12);
    clear.fontSize = 12.5;
    clear.onClick = ^{ [M() clearLog]; };
    NSStackView *head = CCHStack(@[ title, CCSpacer(), clear ], 12);
    _lines = CCVStack(@[], 0);
    _empty = Muted(L(@"Пока пусто: здесь появится, что скопировано и что не получилось."), 13);
    CCCard *card = Card(CCVStack(@[ _lines, _empty ], 0), NSEdgeInsetsMake(10, 20, 10, 20));
    NSStackView *column = [self columnIn:scroll views:@[ head, card ]];
    Stretch(column, head);
    Stretch(column, card);
    Stretch((NSStackView *)_lines.superview, _lines);
}

- (void)refresh {
    NSArray<DSLogLine *> *log = M().log;
    if (log.count == _shownCount && log.firstObject == _shownFirst) return;
    _shownCount = log.count;
    _shownFirst = log.firstObject;
    for (NSView *v in _lines.arrangedSubviews.copy) [v removeFromSuperview];
    NSDateFormatter *f = [NSDateFormatter new];
    f.dateFormat = @"HH:mm:ss";
    NSUInteger n = 0;
    for (DSLogLine *line in log) {
        if (n++ == 200) break;
        NSString *symbol = line.level == 2 ? @"exclamationmark.triangle.fill" : line.level == 1 ? @"checkmark.circle.fill" : @"info.circle";
        CCIcon *icon = [CCIcon symbol:symbol size:12 weight:NSFontWeightRegular role:line.level == 2 ? CCRoleDanger : line.level == 1 ? CCRoleSuccess : CCRoleMuted];
        CCLabel *time = [CCLabel text:[f stringFromDate:line.date] size:12 weight:NSFontWeightRegular role:CCRoleFaint];
        time.font = CCDigitsFont(12, NSFontWeightRegular);
        CCLabel *text = [CCLabel text:line.text size:13 weight:NSFontWeightRegular role:CCRoleText];
        text.lineBreakMode = NSLineBreakByTruncatingMiddle;
        text.toolTip = line.text;
        [text setContentCompressionResistancePriority:NSLayoutPriorityDefaultLow forOrientation:NSLayoutConstraintOrientationHorizontal];
        [text setContentHuggingPriority:1 forOrientation:NSLayoutConstraintOrientationHorizontal];
        NSStackView *row = CCHStack(@[ icon, time, text ], 10);
        row.alignment = NSLayoutAttributeFirstBaseline;
        row.edgeInsets = NSEdgeInsetsMake(6, 0, 6, 0);
        [_lines addArrangedSubview:row];
        Stretch(_lines, row);
    }
    _empty.hidden = log.count > 0;
}

@end

// ───────────── Settings ─────────────

@interface DSSettingsPage : DSPageView
@end

@implementation DSSettingsPage {
    DSPill *_accessPill;
    CCLabel *_destPath, *_sourcePath;
    CCButton *_sourceReset;
    CCToggle *_auto, *_login;
    DSTextBox *_excluded;
    NSArray<CCChip *> *_themeChips;
}

- (instancetype)initWithFrame:(NSRect)frame {
    if ((self = [super initWithFrame:frame])) [self build];
    return self;
}

- (CCCard *)sectionCard:(NSString *)title rows:(NSArray<NSView *> *)rows {
    CCLabel *label = H2(title);
    NSStackView *stack = CCVStack([@[ label ] arrayByAddingObjectsFromArray:rows], 0);
    [stack setCustomSpacing:4 afterView:label];
    for (NSView *row in rows) Stretch(stack, row);
    return Card(stack, NSEdgeInsetsMake(18, 24, 10, 24));
}

- (void)build {
    DSScrollPage *scroll = [DSScrollPage new];
    [self addSubview:scroll];
    CCPin(scroll, self, NSEdgeInsetsMake(0, 0, 0, 0));
    __weak DSSettingsPage *weak = self;

    _destPath = PathLabel();
    CCButton *change = SmallGhost(L(@"Сменить диск"), @"chevron.down");
    __weak CCButton *weakChange = change;
    change.onClick = ^{ [(DSWindowController *)weak.window.windowController showDriveMenuFrom:weakChange]; };
    _sourcePath = PathLabel();
    CCButton *source = SmallGhost(L(@"Изменить…"), nil);
    source.onClick = ^{ [(DSWindowController *)weak.window.windowController chooseSourceRoot]; };
    _sourceReset = SmallGhost(L(@"Домашняя папка"), nil);
    _sourceReset.toolTip = L(@"Снова предлагать папки из домашней папки");
    _sourceReset.onClick = ^{ [M() setSourceRoot:NSHomeDirectory()]; };
    CCSettingRow *sourceRow = [CCSettingRow rowWithSymbol:@"folder.badge.gearshape" titleKey:L(@"Откуда предлагать папки")
                                                   descKey:L(@"Её подпапки появляются в списке «Что копировать»; отмеченные остаются при смене")
                                                   control:CCHStack(@[ _sourcePath, _sourceReset, source ], 10)];
    sourceRow.showsDivider = NO;
    CCCard *drive = [self sectionCard:L(@"Диск") rows:@[
        [CCSettingRow rowWithSymbol:@"externaldrive" titleKey:L(@"Куда копировать")
                            descKey:L(@"Папка на внешнем диске; внутри — папки с теми же именами, если у папки не выбрано своё место")
                            control:CCHStack(@[ _destPath, change ], 12)],
        sourceRow,
    ]];

    _auto = [CCToggle new];
    _auto.onChange = ^(BOOL on) { [M() setAutoSync:on]; };
    _login = [CCToggle new];
    _login.onChange = ^(BOOL on) { M().launchAtLogin = on; };
    _excluded = [DSTextBox new];
    _excluded.onCommit = ^(NSString *text) { [M() setExcludedText:text]; };
    CCButton *access = SmallGhost(L(@"Открыть настройки"), nil);
    access.onClick = ^{
        if ([DSModel hasFullDiskAccess]) [DSModel openFullDiskAccessSettings];
        else [(DSWindowController *)weak.window.windowController askForFullDiskAccess:nil];
    };
    _accessPill = [DSPill new];
    [_accessPill setContentHuggingPriority:NSLayoutPriorityRequired forOrientation:NSLayoutConstraintOrientationHorizontal];
    CCSettingRow *accessRow = [CCSettingRow rowWithSymbol:@"lock.shield" titleKey:L(@"Полный доступ к диску")
                                                  descKey:L(@"Чтобы macOS не спрашивала про Рабочий стол, Документы и Загрузки: добавьте DriveSync в список")
                                                  control:CCHStack(@[ CCSpacer(), _accessPill, access ], 12)];
    accessRow.showsDivider = NO;
    CCCard *sync = [self sectionCard:L(@"Синхронизация") rows:@[
        [CCSettingRow rowWithSymbol:@"bolt" titleKey:L(@"Синхронизировать автоматически") descKey:L(@"Изменили файл — через несколько секунд копия на месте; подключили диск — догоняет всё")
                            control:_auto],
        [CCSettingRow rowWithSymbol:@"nosign" titleKey:L(@"Не копировать") descKey:L(@"Имена через запятую; *.nosync — по окончанию") control:_excluded],
        [CCSettingRow rowWithSymbol:@"power" titleKey:L(@"Запускать при входе") descKey:L(@"DriveSync работает в фоне со значком в строке меню") control:_login],
        accessRow,
    ]];

    CCButton *export = SmallGhost(L(@"Экспорт…"), @"square.and.arrow.up");
    export.onClick = ^{ [(DSWindowController *)weak.window.windowController exportSettings]; };
    CCButton *import = SmallGhost(L(@"Импорт…"), @"square.and.arrow.down");
    import.onClick = ^{ [(DSWindowController *)weak.window.windowController importSettings]; };
    CCButton *reveal = SmallGhost(L(@"Показать файл"), nil);
    reveal.toolTip = L(@"Показать файл настроек в Finder");
    reveal.onClick = ^{
        [NSWorkspace.sharedWorkspace activateFileViewerSelectingURLs:@[ [NSURL fileURLWithPath:[DSSettings filePath]] ]];
    };
    CCSettingRow *fileRow = [CCSettingRow rowWithSymbol:@"doc.badge.gearshape" titleKey:L(@"Файл настроек")
                                                 descKey:L(@"Диск, папки, их места и режимы, исключения. Экспорт — в файл; импорт заменяет текущие, например с другого компьютера")
                                                 control:CCHStack(@[ export, import, reveal ], 8)];
    fileRow.showsDivider = NO;
    CCCard *file = [self sectionCard:L(@"Настройки DriveSync") rows:@[ fileRow ]];

    NSMutableArray *chips = [NSMutableArray array];
    NSArray *titles = @[ L(@"Тёмная"), L(@"Светлая"), L(@"Как в системе") ];
    NSArray *modes = @[ @"dark", @"light", @"system" ];
    for (NSUInteger i = 0; i < modes.count; i++) {
        CCChip *chip = [CCChip chipWithTitle:titles[i]];
        NSString *mode = modes[i];
        chip.onClick = ^{
            M().settings.theme = mode;
            [M() saveSettings];
            [CCTheme applyMode:mode];
            [weak refresh];
        };
        [chips addObject:chip];
    }
    _themeChips = chips;
    CCSettingRow *themeRow = [CCSettingRow rowWithSymbol:@"paintpalette" titleKey:L(@"Тема") descKey:L(@"Как у JuiceDownloader") control:CCHStack(chips, 8)];
    themeRow.showsDivider = NO;
    CCCard *look = [self sectionCard:L(@"Вид") rows:@[ themeRow ]];

    NSStackView *column = [self columnIn:scroll views:@[ H1(L(@"Настройки")), drive, sync, file, look ]];
    [column setCustomSpacing:20 afterView:column.arrangedSubviews.firstObject];
    for (NSView *card in @[ drive, sync, file, look ]) Stretch(column, card);
}

- (void)refresh {
    DSSettings *s = M().settings;
    if ([DSModel hasFullDiskAccess]) [_accessPill setText:L(@"Включён") symbol:@"checkmark" tone:DSToneSuccess];
    else [_accessPill setText:L(@"Выключен") symbol:@"xmark" tone:DSToneWarning];
    _destPath.stringValue = s.destinationRoot.length ? s.destinationRoot : L(@"Не выбран");
    _destPath.toolTip = s.destinationRoot;
    NSString *source = [M() sourceFolder];
    _sourcePath.stringValue = s.sourceRoot.length ? DSAbbreviate(source) : L(@"Домашняя папка");
    _sourcePath.toolTip = source;
    _sourceReset.hidden = !s.sourceRoot.length;
    [_auto setOn:s.autoSync animated:NO];
    [_login setOn:M().launchAtLogin animated:NO];
    if (!_excluded.field.currentEditor) _excluded.field.stringValue = [s.excluded componentsJoinedByString:@", "];
    NSArray *modes = @[ @"dark", @"light", @"system" ];
    for (NSUInteger i = 0; i < _themeChips.count; i++) _themeChips[i].checked = [s.theme isEqualToString:modes[i]];
}

@end

// ───────────── Full Disk Access ─────────────

/// DriveSync's own icon that can be dragged out like the app in Finder: drop it on the Full Disk Access list.
@interface DSDragApp : NSView <NSDraggingSource>
@end

@implementation DSDragApp {
    NSImage *_icon;
}
- (instancetype)initWithFrame:(NSRect)frame {
    if ((self = [super initWithFrame:frame])) {
        self.translatesAutoresizingMaskIntoConstraints = NO;
        _icon = [NSWorkspace.sharedWorkspace iconForFile:NSBundle.mainBundle.bundlePath];
        CCSize(self, 64, 64);
        self.toolTip = L(@"Перетащите в список «Полный доступ к диску»");
    }
    return self;
}
- (void)drawRect:(NSRect)dirtyRect { [_icon drawInRect:self.bounds]; }
- (void)resetCursorRects { [self addCursorRect:self.bounds cursor:NSCursor.openHandCursor]; }
- (BOOL)acceptsFirstMouse:(NSEvent *)event { return YES; }
- (void)mouseDown:(NSEvent *)event {}
- (void)mouseDragged:(NSEvent *)event {
    NSURL *url = NSBundle.mainBundle.bundleURL;
    NSDraggingItem *item = [[NSDraggingItem alloc] initWithPasteboardWriter:url];
    [item setDraggingFrame:self.bounds contents:_icon];
    [self beginDraggingSessionWithItems:@[ item ] event:event source:self];
}
- (NSDragOperation)draggingSession:(NSDraggingSession *)session sourceOperationMaskForDraggingContext:(NSDraggingContext)context {
    return NSDragOperationCopy | NSDragOperationLink | NSDragOperationGeneric;
}
@end

/// Laid over the whole window at launch while DriveSync lacks Full Disk Access. Polls every 1.5 s and closes itself.
@interface DSAccessOverlay : CCFlippedView <CCLive>
@property (nonatomic, copy, nullable) void (^onDone)(void);
- (void)show;
@end

@implementation DSAccessOverlay {
    CCBox *_backdrop;
    CCCard *_card;
    NSTimer *_poll;
}

static NSView *Step(NSString *number, NSString *text) {
    CCLabel *n = [CCLabel text:number size:12 weight:NSFontWeightBold role:CCRoleAccent];
    n.alignment = NSTextAlignmentCenter;
    CCBox *badge = [[CCBox alloc] initWithFrame:NSZeroRect];
    badge.translatesAutoresizingMaskIntoConstraints = NO;
    badge.radius = 11;
    badge.fill = ^NSColor *{ return CCTheme.accentSoft; };
    CCSize(badge, 22, 22);
    [badge addSubview:n];
    [NSLayoutConstraint activateConstraints:@[
        [n.centerXAnchor constraintEqualToAnchor:badge.centerXAnchor],
        [n.centerYAnchor constraintEqualToAnchor:badge.centerYAnchor],
    ]];
    CCLabel *label = [CCLabel text:text size:13 weight:NSFontWeightRegular role:CCRoleText];
    label.wraps = YES;
    [label setContentCompressionResistancePriority:NSLayoutPriorityDefaultLow forOrientation:NSLayoutConstraintOrientationHorizontal];
    NSStackView *row = CCHStack(@[ badge, label ], 12);
    row.alignment = NSLayoutAttributeTop;
    return row;
}

- (instancetype)initWithFrame:(NSRect)frame {
    if ((self = [super initWithFrame:frame])) {
        self.translatesAutoresizingMaskIntoConstraints = NO;
        self.wantsLayer = YES;
        self.hidden = YES;
        _backdrop = [[CCBox alloc] initWithFrame:NSZeroRect];
        _backdrop.translatesAutoresizingMaskIntoConstraints = NO;
        _backdrop.fill = ^NSColor *{ return CCTheme.overlay; };
        [self addSubview:_backdrop];
        CCPin(_backdrop, self, NSEdgeInsetsMake(0, 0, 0, 0));

        CCIconTile *tile = [CCIconTile tileWithSymbol:@"lock.shield.fill" size:56 radius:16 iconSize:26];
        tile.gradient = ^NSArray<NSColor *> *{ return CCTheme.accentGradient; };
        tile.icon.role = CCRoleOnAccent;
        CCLabel *title = H2(L(@"Нужен полный доступ к диску"));
        CCLabel *body = Muted(L(@"Без него macOS будет спрашивать разрешение отдельно для Рабочего стола, Документов, Загрузок и внешнего диска, а часть файлов DriveSync просто не увидит."), 13);
        body.wraps = YES;
        NSView *s1 = Step(@"1", L(@"Откройте настройки кнопкой ниже."));
        NSView *s2 = Step(@"2", L(@"Включите переключатель у DriveSync. Если его нет в списке — перетащите туда значок ниже."));
        NSView *s3 = Step(@"3", L(@"Если macOS предложит «Выйти и открыть снова» — согласитесь. Это окно закроется само."));
        CCButton *open = [CCButton buttonWithStyle:CCButtonPrimary title:L(@"Открыть настройки") symbol:@"gearshape"];
        open.padding = NSEdgeInsetsMake(9, 16, 9, 16);
        open.fontSize = 13.5;
        open.onClick = ^{ [DSModel openFullDiskAccessSettings]; };
        CCButton *finder = [CCButton buttonWithStyle:CCButtonGhost title:L(@"Показать в Finder") symbol:nil];
        finder.padding = NSEdgeInsetsMake(9, 14, 9, 14);
        finder.fontSize = 13;
        finder.toolTip = L(@"Приложение можно перетащить из Finder прямо в список");
        finder.onClick = ^{ [NSWorkspace.sharedWorkspace activateFileViewerSelectingURLs:@[ NSBundle.mainBundle.bundleURL ]]; };
        __weak DSAccessOverlay *weak = self;
        CCButton *later = [CCButton buttonWithStyle:CCButtonSubtle title:L(@"Позже") symbol:nil];
        later.padding = NSEdgeInsetsMake(9, 14, 9, 14);
        later.fontSize = 13;
        later.onClick = ^{ [weak finish]; };
        NSStackView *buttons = CCHStack(@[ open, finder, CCSpacer(), later ], 10);
        CCSpinner *spinner = [[CCSpinner alloc] initWithDiameter:12 lineWidth:2 sweep:270 period:0.9];
        CCLabel *waiting = Caption(L(@"Жду, пока доступ включат…"));
        NSStackView *status = CCHStack(@[ spinner, waiting ], 8);
        DSDragApp *drag = [DSDragApp new];
        CCLabel *dragHint = Caption(L(@"Тяните этот значок в окно настроек ↗"));
        NSStackView *dragRow = CCHStack(@[ drag, dragHint ], 12);
        dragRow.edgeInsets = NSEdgeInsetsMake(0, 30, 0, 0);
        NSStackView *stack = CCVStack(@[ tile, title, body, s1, s2, dragRow, s3, buttons, status ], 12);
        stack.alignment = NSLayoutAttributeLeading;
        [stack setCustomSpacing:16 afterView:tile];
        [stack setCustomSpacing:6 afterView:title];
        [stack setCustomSpacing:18 afterView:body];
        [stack setCustomSpacing:8 afterView:s2];
        [stack setCustomSpacing:8 afterView:dragRow];
        [stack setCustomSpacing:22 afterView:s3];
        [stack setCustomSpacing:14 afterView:buttons];
        for (NSView *v in @[ body, s1, s2, s3, buttons ]) Stretch(stack, v);
        _card = Card(stack, NSEdgeInsetsMake(26, 28, 22, 28));
        _card.radius = 22;
        [self addSubview:_card];
        [NSLayoutConstraint activateConstraints:@[
            [_card.centerXAnchor constraintEqualToAnchor:self.centerXAnchor],
            [_card.centerYAnchor constraintEqualToAnchor:self.centerYAnchor constant:10],
            [_card.widthAnchor constraintEqualToConstant:520],
        ]];
    }
    return self;
}

- (BOOL)isFlipped { return YES; }
- (void)mouseDown:(NSEvent *)event {}
- (void)scrollWheel:(NSEvent *)event {}
- (BOOL)acceptsFirstMouse:(NSEvent *)event { return YES; }

- (void)show {
    [DSModel registerForFullDiskAccess];
    self.hidden = NO;
    [self.superview addSubview:self positioned:NSWindowAbove relativeTo:nil];
    CCWithoutAnimation(^{ self.layer.opacity = 0; });
    CCAnimateNumber(self.layer, @"opacity", 1, 220, CCEaseOut, 0);
    CCTransformView(_card, CCXformMake(0.96, 8, 0), 0, nil);
    CCTransformView(_card, CCXformIdentity(), 420, CCEaseBack(0.4));
    [_poll invalidate];
    __weak DSAccessOverlay *weak = self;
    _poll = [NSTimer scheduledTimerWithTimeInterval:1.5 repeats:YES block:^(NSTimer *t) {
        if ([DSModel hasFullDiskAccess]) [weak finish];
    }];
    _poll.tolerance = 0.3;
}

- (void)finish {
    [_poll invalidate];
    _poll = nil;
    CCAnimateNumber(self.layer, @"opacity", 0, 180, CCEaseIn, 0);
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(0.2 * NSEC_PER_SEC)), dispatch_get_main_queue(), ^{
        self.hidden = YES;
        CCWithoutAnimation(^{ self.layer.opacity = 1; });
    });
    void (^done)(void) = self.onDone;
    self.onDone = nil;
    if (done) done();
}

@end

// ───────────── lists in a popover ─────────────

/// The content of the list popovers: a title, a line of explanation, rows that scroll, buttons at the bottom.
@interface DSListController : NSViewController
@property (nonatomic, copy) NSString *heading, *note;
/// Rows already built (DSListRow, group headers).
@property (nonatomic, copy) NSArray<NSView *> *rows;
@property (nonatomic, copy) NSArray<CCButton *> *buttons;
@end

@implementation DSListController

- (void)loadView {
    // The app's own card colour, not the popover's grey glass.
    CCBox *root = [[CCBox alloc] initWithFrame:NSMakeRect(0, 0, 500, 200)];
    root.fill = ^NSColor *{ return CCTheme.card; };
    root.translatesAutoresizingMaskIntoConstraints = NO;
    CCLabel *title = [CCLabel text:self.heading size:15 weight:NSFontWeightSemibold role:CCRoleText];
    CCLabel *note = Muted(self.note ?: @"", 12.5);
    note.wraps = YES;
    note.hidden = !self.note.length;
    DSScrollPage *scroll = [DSScrollPage new];
    NSStackView *list = CCVStack(self.rows, 0);
    [scroll.document addSubview:list];
    CCPin(list, scroll.document, NSEdgeInsetsMake(0, 0, 0, 0));
    for (NSView *row in self.rows) Stretch(list, row);
    CGFloat height = 0;
    for (NSView *row in self.rows) height += row.fittingSize.height;
    [scroll.heightAnchor constraintEqualToConstant:MIN(MAX(height, 30), 340)].active = YES;
    NSMutableArray *bar = [NSMutableArray arrayWithObject:CCSpacer()];
    [bar addObjectsFromArray:self.buttons];
    NSStackView *buttons = CCHStack(bar, 8);
    NSStackView *stack = CCVStack(@[ title, note, scroll, buttons ], 10);
    stack.alignment = NSLayoutAttributeLeading;
    for (NSView *v in @[ note, scroll, buttons ]) Stretch(stack, v);
    [root addSubview:stack];
    CCPin(stack, root, NSEdgeInsetsMake(16, 18, 14, 18));
    [root.widthAnchor constraintEqualToConstant:500].active = YES;
    self.view = root;
    self.preferredContentSize = root.fittingSize;
}

@end

/// One line of a list: icon, text truncated in the middle (all of it in the tooltip), a tag, a value on the right.
static NSView *ListRow(NSString *symbol, CCRole role, NSString *text, NSString *tag, DSTone tagTone, NSString *value) {
    CCIcon *icon = [CCIcon symbol:symbol size:12 weight:NSFontWeightRegular role:role];
    [icon.widthAnchor constraintEqualToConstant:16].active = YES;
    CCLabel *label = [CCLabel text:text size:12.5 weight:NSFontWeightRegular role:CCRoleText];
    label.lineBreakMode = NSLineBreakByTruncatingMiddle;
    label.toolTip = text;
    [label setContentCompressionResistancePriority:NSLayoutPriorityDefaultLow forOrientation:NSLayoutConstraintOrientationHorizontal];
    [label setContentHuggingPriority:1 forOrientation:NSLayoutConstraintOrientationHorizontal];
    NSMutableArray *views = [@[ icon, label ] mutableCopy];
    if (tag.length) {
        DSPill *pill = [DSPill new];
        [pill setText:tag symbol:tagTone == DSToneAccent ? @"plus" : @"clock.arrow.circlepath" tone:tagTone];
        [views addObject:pill];
    }
    if (value.length) {
        CCLabel *v = [CCLabel text:value size:12 weight:NSFontWeightRegular role:CCRoleMuted];
        v.font = CCDigitsFont(12, NSFontWeightRegular);
        v.alignment = NSTextAlignmentRight;
        [v.widthAnchor constraintGreaterThanOrEqualToConstant:64].active = YES;
        [views addObject:v];
    }
    NSStackView *row = CCHStack(views, 8);
    row.edgeInsets = NSEdgeInsetsMake(5, 2, 5, 2);
    return row;
}

static NSView *GroupHeader(NSString *title, NSString *detail, CCButton *button) {
    CCLabel *t = [CCLabel text:title size:13 weight:NSFontWeightSemibold role:CCRoleText];
    CCLabel *d = Muted(detail, 12);
    NSMutableArray *views = [@[ t, d, CCSpacer() ] mutableCopy];
    if (button) [views addObject:button];
    NSStackView *row = CCHStack(views, 8);
    row.edgeInsets = NSEdgeInsetsMake(10, 0, 4, 0);
    return row;
}

// ───────────── a folder's own settings ─────────────

/// Where one folder goes and how: its place on the drive and the mode (add, or mirror after a look at what goes).
@interface DSFolderSettingsController : NSViewController
- (instancetype)initWithFolder:(DSFolder *)folder;
@property (nonatomic, copy, nullable) void (^onChooseDestination)(void);
@property (nonatomic, copy, nullable) void (^onCompare)(void);
- (void)refresh;
- (void)chooseMirror:(BOOL)on;
- (void)chooseMode:(NSInteger)mode;
@end

@implementation DSFolderSettingsController {
    DSFolder *_folder;
    CCLabel *_where, *_modeNote, *_confirmText, *_confirmList;
    CCButton *_resetWhere, *_enable, *_cancel;
    CCChip *_add, *_mirror, *_mirrorBack;
    NSStackView *_confirm, *_stack;
    CCSpinner *_spinner;
    BOOL _counting;
    NSInteger _pending;   // the mode being confirmed: 1 Mac → drive, 2 drive → Mac
}

- (instancetype)initWithFolder:(DSFolder *)folder {
    if ((self = [super initWithNibName:nil bundle:nil])) _folder = folder;
    return self;
}

static CCLabel *Section(NSString *text) { return [CCLabel text:text size:12 weight:NSFontWeightSemibold role:CCRoleMuted]; }

- (void)loadView {
    // The app's own card colour, not the popover's grey glass.
    CCBox *root = [[CCBox alloc] initWithFrame:NSMakeRect(0, 0, 500, 200)];
    root.fill = ^NSColor *{ return CCTheme.card; };
    root.translatesAutoresizingMaskIntoConstraints = NO;
    __weak DSFolderSettingsController *weak = self;
    CCLabel *title = [CCLabel text:[NSString stringWithFormat:L(@"Настройки папки — %@"), FolderTitle(_folder)] size:15 weight:NSFontWeightSemibold role:CCRoleText];
    CCLabel *from = Muted(DSAbbreviate(_folder.path), 12);
    from.lineBreakMode = NSLineBreakByTruncatingMiddle;

    _where = [CCLabel text:@"" size:13 weight:NSFontWeightMedium role:CCRoleText];
    _where.lineBreakMode = NSLineBreakByTruncatingMiddle;
    CCButton *change = SmallGhost(L(@"Изменить…"), nil);
    change.onClick = ^{ DSFolderSettingsController *s = weak; if (s.onChooseDestination) s.onChooseDestination(); };
    _resetWhere = SmallGhost(L(@"По умолчанию"), nil);
    _resetWhere.toolTip = L(@"Копировать в корень диска, в папку с тем же именем");
    _resetWhere.onClick = ^{ DSFolderSettingsController *s = weak; [M() setFolder:s->_folder destination:nil]; [s refresh]; };
    NSStackView *whereButtons = CCHStack(@[ change, _resetWhere, CCSpacer() ], 8);
    // Buttons keep their own height even when "Default" is hidden.
    whereButtons.alignment = NSLayoutAttributeCenterY;
    for (NSView *b in @[ change, _resetWhere ]) [b setContentHuggingPriority:NSLayoutPriorityRequired forOrientation:NSLayoutConstraintOrientationVertical];

    _add = [CCChip chipWithTitle:L(@"Добавлять")];
    _add.onClick = ^{ DSFolderSettingsController *s = weak; [s chooseMode:0]; };
    NSString *here = [M() sourceVolumeOf:_folder], *drive = [M() driveVolume];
    _mirror = [CCChip chipWithTitle:[NSString stringWithFormat:L(@"Зеркало: %@ → %@"), here, drive]];
    _mirror.toolTip = [NSString stringWithFormat:L(@"Работаете на %@, %@ повторяет его"), here, drive];
    _mirror.onClick = ^{ DSFolderSettingsController *s = weak; [s chooseMode:1]; };
    _mirrorBack = [CCChip chipWithTitle:[NSString stringWithFormat:L(@"Зеркало: %@ → %@"), drive, here]];
    _mirrorBack.toolTip = [NSString stringWithFormat:L(@"Работаете на %@, %@ повторяет его"), drive, here];
    _mirrorBack.onClick = ^{ DSFolderSettingsController *s = weak; [s chooseMode:2]; };
    NSStackView *modes = CCVStack(@[ _add, _mirror, _mirrorBack ], 6);
    modes.alignment = NSLayoutAttributeLeading;
    _modeNote = Muted(@"", 12.5);
    _modeNote.wraps = YES;

    _spinner = [[CCSpinner alloc] initWithDiameter:12 lineWidth:2 sweep:270 period:0.9];
    _confirmText = [CCLabel text:@"" size:12.5 weight:NSFontWeightMedium role:CCRoleWarning];
    _confirmText.wraps = YES;
    [_confirmText setContentCompressionResistancePriority:NSLayoutPriorityDefaultLow forOrientation:NSLayoutConstraintOrientationHorizontal];
    NSStackView *confirmHead = CCHStack(@[ _spinner, _confirmText ], 8);
    confirmHead.alignment = NSLayoutAttributeTop;
    _confirmList = Caption(@"");
    _confirmList.wraps = YES;
    _enable = [CCButton buttonWithStyle:CCButtonPrimary title:L(@"Включить зеркало") symbol:nil];
    _enable.padding = NSEdgeInsetsMake(6, 12, 6, 12);
    _enable.fontSize = 12.5;
    _enable.onClick = ^{
        DSFolderSettingsController *s = weak;
        s->_confirm.hidden = YES;
        [M() setFolder:s->_folder mirror:YES fromDrive:s->_pending == 2];
        [s refresh];
    };
    _cancel = SmallGhost(L(@"Отмена"), nil);
    _cancel.onClick = ^{ DSFolderSettingsController *s = weak; s->_confirm.hidden = YES; s->_pending = 0; [s refresh]; };
    NSStackView *confirmButtons = CCHStack(@[ CCSpacer(), _cancel, _enable ], 8);
    _confirm = CCVStack(@[ confirmHead, _confirmList, confirmButtons ], 8);
    _confirm.alignment = NSLayoutAttributeLeading;
    for (NSView *v in @[ confirmHead, _confirmList, confirmButtons ]) Stretch(_confirm, v);
    _confirm.edgeInsets = NSEdgeInsetsMake(10, 12, 10, 12);
    _confirm.wantsLayer = YES;
    _confirm.layer.cornerRadius = 10;
    _confirm.hidden = YES;

    CCButton *compare = SmallGhost(L(@"Сравнить с диском…"), @"arrow.left.arrow.right");
    compare.toolTip = [NSString stringWithFormat:L(@"Показать, чем папка на %@ и на %@ отличаются, и сделать одну точной копией другой"), here, drive];
    compare.onClick = ^{ DSFolderSettingsController *s = weak; if (s.onCompare) s.onCompare(); };
    NSStackView *compareLine = CCHStack(@[ compare, CCSpacer() ], 8);
    compareLine.alignment = NSLayoutAttributeCenterY;
    [compare setContentHuggingPriority:NSLayoutPriorityRequired forOrientation:NSLayoutConstraintOrientationVertical];
    _stack = CCVStack(@[ title, from, Section(L(@"Куда")), _where, whereButtons, Section(L(@"Режим")), modes, _modeNote, _confirm,
                         Section(L(@"Сравнение")), compareLine ], 6);
    [_stack setCustomSpacing:14 afterView:_confirm];
    [_stack setCustomSpacing:14 afterView:_modeNote];
    _stack.alignment = NSLayoutAttributeLeading;
    [_stack setCustomSpacing:14 afterView:from];
    [_stack setCustomSpacing:14 afterView:whereButtons];
    [_stack setCustomSpacing:10 afterView:modes];
    for (NSView *v in @[ from, _where, whereButtons, modes, _modeNote, _confirm, compareLine ]) Stretch(_stack, v);
    [root addSubview:_stack];
    // Pinned at the top only: if the popover is taller than its content, the room stays below and no button stretches.
    _stack.translatesAutoresizingMaskIntoConstraints = NO;
    [NSLayoutConstraint activateConstraints:@[
        [_stack.topAnchor constraintEqualToAnchor:root.topAnchor constant:16],
        [_stack.leadingAnchor constraintEqualToAnchor:root.leadingAnchor constant:18],
        [_stack.trailingAnchor constraintEqualToAnchor:root.trailingAnchor constant:-18],
        [_stack.bottomAnchor constraintLessThanOrEqualToAnchor:root.bottomAnchor constant:-16],
    ]];
    NSLayoutConstraint *snug = [_stack.bottomAnchor constraintEqualToAnchor:root.bottomAnchor constant:-16];
    snug.priority = NSLayoutPriorityDefaultLow;
    snug.active = YES;
    [_stack setHuggingPriority:NSLayoutPriorityRequired forOrientation:NSLayoutConstraintOrientationVertical];
    // Wrapped text is measured at the popover's real width, so its height is right from the first layout.

    [root.widthAnchor constraintEqualToConstant:500].active = YES;
    self.view = root;
    [self refresh];
}

- (void)fit {
    // Wrapped text is measured at the width it really gets, then the popover takes the height that needs.
    [self.view layoutSubtreeIfNeeded];
    [self.view layoutSubtreeIfNeeded];
    self.preferredContentSize = self.view.fittingSize;
}

- (void)refresh {
    DSModel *m = M();
    _confirm.layer.backgroundColor = CCTheme.warningSoft.CGColor;
    NSString *dest = [m.settings destinationFor:_folder];
    _where.stringValue = m.settings.destinationRoot.length ? dest : L(@"Диск не выбран");
    _where.toolTip = dest;
    _resetWhere.hidden = !_folder.destination.length;
    NSInteger mode = !_folder.mirror ? 0 : _folder.mirrorFromDrive ? 2 : 1;
    [self showMode:_confirm.hidden ? mode : _pending];
    [self fit];
}

static NSString *ModeNote(NSInteger mode, NSString *here, NSString *drive) {
    if (mode == 0)
        return [NSString stringWithFormat:L(@"Добавлять: новые и изменённые файлы копируются с %@ на %@. На %@ ничего не удаляется, более новые файлы там не трогаются."), here, drive, drive];
    NSString *from = mode == 1 ? here : drive, *to = mode == 1 ? drive : here;
    return [NSString stringWithFormat:L(@"Зеркало %@ → %@: работаете в папке на %@, а на %@ она становится такой же — новое и изменённое копируется, удалённое уходит в корзину на %@. С %@ на %@ ничего не копируется."),
            from, to, from, to, to, to, from];
}

- (void)showMode:(NSInteger)mode {
    _add.checked = mode == 0;
    _mirror.checked = mode == 1;
    _mirrorBack.checked = mode == 2;
    _modeNote.stringValue = ModeNote(mode, [M() sourceVolumeOf:_folder], [M() driveVolume]);
}

- (void)chooseMirror:(BOOL)on { [self chooseMode:on ? 1 : 0]; }

- (void)chooseMode:(NSInteger)mode {
    NSInteger current = !_folder.mirror ? 0 : _folder.mirrorFromDrive ? 2 : 1;
    if (mode == current) { _confirm.hidden = YES; [self refresh]; return; }
    if (mode == 0) {
        _confirm.hidden = YES;
        [M() setFolder:_folder mirror:NO];
        [self refresh];
        return;
    }
    // Before a mirror removes anything: what would go, counted on the side that becomes the copy.
    BOOL back = mode == 2;
    NSString *target = back ? [M() sourceVolumeOf:_folder] : [M() driveVolume];
    _pending = mode;
    [self showMode:mode];
    _confirm.hidden = NO;
    _confirmList.stringValue = @"";
    _enable.enabled = NO;
    if (![M().settings destinationAvailable]) {
        _spinner.hidden = YES;
        _confirmText.stringValue = [NSString stringWithFormat:L(@"Подключите диск: сначала посмотрю, что уйдёт в корзину на %@."), target];
        [self fit];
        return;
    }
    _spinner.hidden = NO;
    _confirmText.stringValue = [NSString stringWithFormat:L(@"Смотрю, что уйдёт в корзину на %@…"), target];
    [self fit];
    __weak DSFolderSettingsController *weak = self;
    [M() previewMirror:_folder fromDrive:back done:^(DSStats *stats) {
        DSFolderSettingsController *s = weak;
        if (!s || s->_confirm.hidden || s->_pending != mode) return;
        s->_spinner.hidden = YES;
        s->_enable.enabled = YES;
        if (!stats.extraCount && !stats.replacedCount) {
            s->_confirmText.stringValue = [NSString stringWithFormat:L(@"На %@ нет лишнего: включение ничего не уберёт."), target];
        } else {
            NSString *extra = CCFormatCount(stats.extraCount), *bytes = DSFormatBytes(stats.extraBytes), *replaced = CCFormatCount(stats.replacedCount);
            s->_confirmText.stringValue =
                !stats.replacedCount ? [NSString stringWithFormat:L(@"В корзину на %@ уйдёт лишнее: %@ (%@)."), target, extra, bytes]
                : !stats.extraCount ? [NSString stringWithFormat:L(@"В корзину на %@ уйдут версии, которые заменятся: %@."), target, replaced]
                : [NSString stringWithFormat:L(@"В корзину на %@ уйдёт: лишнего — %@ (%@), версий, которые заменятся, — %@."), target, extra, bytes, replaced];
            NSArray *first = [stats.extraPaths subarrayWithRange:NSMakeRange(0, MIN(stats.extraPaths.count, (NSUInteger)8))];
            NSString *list = [first componentsJoinedByString:@"\n"];
            if (stats.extraPaths.count > first.count) list = [list stringByAppendingFormat:@"\n%@", [NSString stringWithFormat:L(@"и ещё %@"), CCFormatCount((long long)(stats.extraPaths.count - first.count))]];
            s->_confirmList.stringValue = list;
        }
        [s fit];
    }];
}

@end

// ───────────── compare a folder with its copy on the drive ─────────────

/// A sheet that Escape closes.
@interface DSSheet : NSPanel
@end
@implementation DSSheet
- (BOOL)canBecomeKeyWindow { return YES; }
- (void)cancelOperation:(id)sender { [self.sheetParent endSheet:self returnCode:NSModalResponseCancel]; }
@end

/// What differs between a folder and its copy on the drive, and the two ways to make them equal.
@interface DSCompareView : CCFlippedView
- (instancetype)initWithFolder:(DSFolder *)folder;
@property (nonatomic, copy) void (^onClose)(void);
@end

@implementation DSCompareView {
    DSFolder *_folder;
    NSStackView *_stack, *_summary, *_list;
    DSScrollPage *_scroll;
    NSLayoutConstraint *_scrollHeight;
    CCLabel *_status, *_effect;
    CCSpinner *_spinner;
    CCButton *_likeMac, *_likeDrive, *_close;
    NSString *_here, *_drive;
}

- (instancetype)initWithFolder:(DSFolder *)folder {
    if ((self = [super initWithFrame:NSMakeRect(0, 0, 640, 420)])) {
        _folder = folder;
        self.translatesAutoresizingMaskIntoConstraints = NO;
        __weak DSCompareView *weak = self;
        DSSettings *settings = M().settings;
        CCLabel *title = [CCLabel text:[NSString stringWithFormat:L(@"Сравнение — %@"), FolderTitle(folder)] size:17 weight:NSFontWeightSemibold role:CCRoleText];
        CCLabel *paths = Muted([NSString stringWithFormat:@"%@  ↔  %@", DSAbbreviate(folder.path), [settings destinationFor:folder]], 12);
        paths.lineBreakMode = NSLineBreakByTruncatingMiddle;
        _spinner = [[CCSpinner alloc] initWithDiameter:12 lineWidth:2 sweep:270 period:0.9];
        _status = Muted(L(@"Сравниваю…"), 12.5);
        NSStackView *statusLine = CCHStack(@[ _spinner, _status, CCSpacer() ], 8);
        _summary = CCHStack(@[], 8);
        _scroll = [DSScrollPage new];
        _list = CCVStack(@[], 0);
        [_scroll.document addSubview:_list];
        CCPin(_list, _scroll.document, NSEdgeInsetsMake(0, 0, 0, 0));
        _scrollHeight = [_scroll.heightAnchor constraintEqualToConstant:40];
        _scrollHeight.active = YES;
        _effect = Muted(@"", 12);
        _effect.wraps = YES;
        _close = SmallGhost(L(@"Закрыть"), nil);
        _close.onClick = ^{ DSCompareView *s = weak; if (s.onClose) s.onClose(); };
        NSString *here = [M() sourceVolumeOf:folder], *drive = [M() driveVolume];
        _here = here; _drive = drive;
        _likeDrive = SmallGhost([NSString stringWithFormat:L(@"Как на %@"), drive], @"arrow.left");
        _likeDrive.toolTip = [NSString stringWithFormat:L(@"Сделать папку на %@ точной копией папки на %@"), here, drive];
        _likeDrive.onClick = ^{ [weak makeExact:YES]; };
        _likeMac = [CCButton buttonWithStyle:CCButtonPrimary title:[NSString stringWithFormat:L(@"Как на %@"), here] symbol:@"arrow.right"];
        _likeMac.padding = NSEdgeInsetsMake(8, 14, 8, 14);
        _likeMac.fontSize = 12.5;
        _likeMac.toolTip = [NSString stringWithFormat:L(@"Сделать папку на %@ точной копией папки на %@"), drive, here];
        _likeMac.onClick = ^{ [weak makeExact:NO]; };
        _likeMac.enabled = _likeDrive.enabled = NO;
        NSStackView *buttons = CCHStack(@[ _close, CCSpacer(), _likeDrive, _likeMac ], 8);
        _stack = CCVStack(@[ title, paths, statusLine, _summary, _scroll, _effect, buttons ], 10);
        _stack.alignment = NSLayoutAttributeLeading;
        [_stack setCustomSpacing:4 afterView:title];
        [_stack setCustomSpacing:14 afterView:paths];
        for (NSView *v in @[ paths, statusLine, _scroll, _effect, buttons ]) Stretch(_stack, v);
        [self addSubview:_stack];
        CCPin(_stack, self, NSEdgeInsetsMake(22, 24, 18, 24));
        [self.widthAnchor constraintEqualToConstant:640].active = YES;
        _summary.hidden = _scroll.hidden = _effect.hidden = YES;
        [self load];
    }
    return self;
}

static DSPill *Count(NSString *text, NSString *symbol, DSTone tone) {
    DSPill *pill = [DSPill new];
    [pill setText:text symbol:symbol tone:tone];
    return pill;
}

- (void)load {
    if (![M().settings destinationAvailable]) {
        _spinner.hidden = YES;
        _status.stringValue = L(@"Диск не подключён: сравнивать не с чем.");
        return;
    }
    __weak DSCompareView *weak = self;
    [M() compare:_folder done:^(DSStats *st) { [weak show:st]; }];
}

- (void)show:(DSStats *)st {
    _spinner.hidden = YES;
    NSMutableArray *onlyMac = [NSMutableArray array], *macNewer = [NSMutableArray array], *driveNewer = [NSMutableArray array];
    for (NSDictionary *item in st.plannedItems) {
        if (![item[@"newer"] boolValue]) [onlyMac addObject:item];
        else if ([item[@"targetNewer"] boolValue]) [driveNewer addObject:item];
        else [macNewer addObject:item];
    }
    long long onlyMacCount = st.plannedCount - st.replacedCount, differ = st.replacedCount;
    if (!st.plannedCount && !st.extraCount) {
        _status.stringValue = [NSString stringWithFormat:L(@"Папки одинаковые (файлов: %@). Делать ничего не нужно."), CCFormatCount(st.unchanged)];
        if (st.errors.count) _status.stringValue = st.errors.firstObject;
        return;
    }
    _status.stringValue = [NSString stringWithFormat:L(@"Совпадают файлов: %@. Различия (в файлах):"), CCFormatCount(st.unchanged)];
    for (NSView *v in _summary.arrangedSubviews.copy) [v removeFromSuperview];
    [_summary addArrangedSubview:Count([NSString stringWithFormat:L(@"Только на %@: %@"), _here, CCFormatCount(onlyMacCount)], @"internaldrive", DSToneAccent)];
    [_summary addArrangedSubview:Count([NSString stringWithFormat:L(@"Только на %@: %@"), _drive, CCFormatCount(st.extraCount)], @"externaldrive", DSToneWarning)];
    [_summary addArrangedSubview:Count([NSString stringWithFormat:L(@"Отличаются: %@"), CCFormatCount(differ)], @"doc.on.doc", DSToneMuted)];
    _summary.hidden = NO;

    NSMutableArray<NSView *> *rows = [NSMutableArray array];
    void (^group)(NSString *, long long, NSArray *, NSView *(^)(id)) = ^(NSString *name, long long count, NSArray *items, NSView *(^make)(id)) {
        if (!count) return;
        [rows addObject:GroupHeader(name, CCFormatCount(count), nil)];
        for (id item in items) [rows addObject:make(item)];
        if (items.count >= 200)
            [rows addObject:ListRow(@"ellipsis", CCRoleMuted, L(@"и другие — показаны первые 200"), nil, DSToneAccent, nil)];
    };
    group([NSString stringWithFormat:L(@"Только на %@"), _here], onlyMacCount, onlyMac, ^NSView *(NSDictionary *i) {
        return ListRow(@"internaldrive", CCRoleMuted, i[@"path"], nil, DSToneAccent, DSFormatBytes([i[@"size"] doubleValue]));
    });
    group([NSString stringWithFormat:L(@"Только на %@"), _drive], st.extraCount, st.extraPaths, ^NSView *(NSString *p) {
        return ListRow([p hasSuffix:@"/"] ? @"folder" : @"externaldrive", CCRoleMuted, p, nil, DSToneAccent, nil);
    });
    NSMutableArray *diff = [macNewer mutableCopy];
    [diff addObjectsFromArray:driveNewer];
    group(L(@"Отличаются"), differ, diff, ^NSView *(NSDictionary *i) {
        BOOL drive = [i[@"targetNewer"] boolValue];
        return ListRow(@"doc.on.doc", CCRoleMuted, i[@"path"], [NSString stringWithFormat:L(@"новее на %@"), drive ? _drive : _here], drive ? DSToneWarning : DSToneAccent,
                       [NSString stringWithFormat:@"%@ %@ · %@ %@", _here, DSFormatBytes([i[@"size"] doubleValue]), _drive, DSFormatBytes([i[@"targetSize"] doubleValue])]);
    });
    for (NSView *v in _list.arrangedSubviews.copy) [v removeFromSuperview];
    CGFloat height = 0;
    for (NSView *row in rows) {
        [_list addArrangedSubview:row];
        Stretch(_list, row);
        height += row.fittingSize.height;
    }
    _scrollHeight.constant = MIN(MAX(height, 40), 320);
    _scroll.hidden = NO;

    // What each button would put in the Trash, said before it is pressed.
    long long macTrash = st.extraCount + differ, driveTrash = onlyMacCount + differ;
    _effect.stringValue = [NSString stringWithFormat:L(@"«Как на %@»: в корзину на %@ уйдёт файлов: %@. «Как на %@»: в корзину на %@ уйдёт файлов: %@. Из корзины можно вернуть нужное."),
                           _here, _drive, CCFormatCount(macTrash), _drive, _here, CCFormatCount(driveTrash)];
    _effect.hidden = NO;
    _likeMac.enabled = _likeDrive.enabled = YES;
    [self.window setContentSize:self.fittingSize];
}

- (void)makeExact:(BOOL)fromDrive {
    [M() makeExact:_folder fromDrive:fromDrive];
    if (self.onClose) self.onClose();
}

@end

// ═════════════════════════════ window ═════════════════════════════

@interface DSWindow : NSWindow
@end
@implementation DSWindow
- (void)cancelOperation:(id)sender { [M() stop]; }
@end

@implementation DSWindowController {
    NSWindow *_sheet;
    DSBackgroundView *_background;
    NSView *_chrome, *_pageHost;
    NSArray<DSNavItem *> *_navItems;
    NSArray<DSPageView *> *_pages;
    DSPage _shownPage;
    CCBox *_indicator;
    NSLayoutConstraint *_indicatorTop;
    CCTween *_indicatorTween;
    CCButton *_themeButton, *_syncButton;
    CCLabel *_statusTitle, *_statusDetail, *_sessionLabel;
    CCIcon *_statusIcon;
    CCSpinner *_spinner;
    CCSmoothBar *_bar;
    DSAccessOverlay *_access;
    NSPopover *_popover;
    id _eventMonitor;
    BOOL _wasDark, _hoverQueued;
}

- (instancetype)init {
    NSRect visible = NSScreen.mainScreen.visibleFrame;
    // First launch: 80 % of the screen's work area, centred. Later the saved frame, never outside the work area.
    CGFloat width = round(visible.size.width * 0.8), height = round(visible.size.height * 0.8);
    NSRect frame = NSMakeRect(NSMidX(visible) - width / 2, NSMidY(visible) - height / 2, width, height);
    DSWindow *window = [[DSWindow alloc] initWithContentRect:frame
                                                   styleMask:NSWindowStyleMaskTitled | NSWindowStyleMaskClosable | NSWindowStyleMaskMiniaturizable |
                                                             NSWindowStyleMaskResizable | NSWindowStyleMaskFullSizeContentView
                                                     backing:NSBackingStoreBuffered
                                                       defer:NO];
    window.title = @"DriveSync";
    window.titleVisibility = NSWindowTitleHidden;
    window.titlebarAppearsTransparent = YES;
    window.toolbar = [[NSToolbar alloc] initWithIdentifier:@"main"];
    window.toolbarStyle = NSWindowToolbarStyleUnified;
    window.titlebarSeparatorStyle = NSTitlebarSeparatorStyleNone;
    window.contentMinSize = NSMakeSize(MIN(900, visible.size.width), MIN(520, visible.size.height));
    window.releasedWhenClosed = NO;
    window.tabbingMode = NSWindowTabbingModeDisallowed;
    window.frameAutosaveName = @"DriveSyncMain";
    // A frame saved on a bigger screen is shrunk, then moved fully inside the work area it lands on.
    NSRect saved = window.frame, area = (window.screen ?: NSScreen.mainScreen).visibleFrame;
    saved.size.width = MIN(saved.size.width, area.size.width);
    saved.size.height = MIN(saved.size.height, area.size.height);
    saved.origin.x = MIN(MAX(saved.origin.x, NSMinX(area)), NSMaxX(area) - saved.size.width);
    saved.origin.y = MIN(MAX(saved.origin.y, NSMinY(area)), NSMaxY(area) - saved.size.height);
    [window setFrame:saved display:NO];
    if ((self = [super initWithWindow:window])) {
        window.delegate = self;
        [self build];
        [self observe];
        window.backgroundColor = CCTheme.bg;
        _shownPage = (DSPage)-1;
        [self showPage:M().page];
        [self refresh];
    }
    return self;
}

- (void)build {
    NSView *root = CCAuto([CCFlippedView new]);
    root.wantsLayer = YES;
    self.window.contentView = root;
    _background = CCAuto([DSBackgroundView new]);
    [root addSubview:_background];
    CCPin(_background, root, NSEdgeInsetsMake(0, 0, 0, 0));
    _chrome = CCAuto([CCFlippedView new]);
    _chrome.wantsLayer = YES;
    [root addSubview:_chrome];
    CCPin(_chrome, root, NSEdgeInsetsMake(0, 0, 0, 0));

    NSView *titlebar = [self buildTitlebar];
    NSView *sidebar = [self buildSidebar];
    _pageHost = CCAuto([CCFlippedView new]);
    [_chrome addSubview:titlebar];
    [_chrome addSubview:sidebar];
    [_chrome addSubview:_pageHost];
    [NSLayoutConstraint activateConstraints:@[
        [titlebar.topAnchor constraintEqualToAnchor:_chrome.topAnchor],
        [titlebar.leadingAnchor constraintEqualToAnchor:_chrome.leadingAnchor],
        [titlebar.trailingAnchor constraintEqualToAnchor:_chrome.trailingAnchor],
        [titlebar.heightAnchor constraintEqualToConstant:52],
        [sidebar.topAnchor constraintEqualToAnchor:titlebar.bottomAnchor constant:4],
        [sidebar.leadingAnchor constraintEqualToAnchor:_chrome.leadingAnchor],
        [sidebar.bottomAnchor constraintEqualToAnchor:_chrome.bottomAnchor],
        [sidebar.widthAnchor constraintEqualToConstant:236],
        [_pageHost.topAnchor constraintEqualToAnchor:titlebar.bottomAnchor constant:4],
        [_pageHost.leadingAnchor constraintEqualToAnchor:sidebar.trailingAnchor],
        [_pageHost.trailingAnchor constraintEqualToAnchor:_chrome.trailingAnchor],
        [_pageHost.bottomAnchor constraintEqualToAnchor:_chrome.bottomAnchor],
    ]];
    _pages = @[ [DSFoldersPage new], [DSLogPage new], [DSSettingsPage new] ];
    for (DSPageView *page in _pages) {
        page.translatesAutoresizingMaskIntoConstraints = NO;
        page.wantsLayer = YES;
        page.hidden = YES;
        [_pageHost addSubview:page];
        CCPin(page, _pageHost, NSEdgeInsetsMake(0, 0, 0, 0));
    }
    _access = [DSAccessOverlay new];
    [root addSubview:_access];
    CCPin(_access, root, NSEdgeInsetsMake(0, 0, 0, 0));
}

- (void)askForFullDiskAccess:(void (^)(void))then {
    void (^previous)(void) = _access.onDone;
    __weak DSWindowController *weak = self;
    _access.onDone = ^{
        if (previous) previous();
        if ([DSModel hasFullDiskAccess]) [M() noteFullDiskAccess];
        [weak refresh];
        if (then) then();
    };
    [self showWindow:nil];
    if (_access.hidden) [_access show];
}

- (NSView *)buildTitlebar {
    NSView *bar = CCAuto([CCFlippedView new]);
    CCIconTile *logo = [CCIconTile tileWithSymbol:@"externaldrive.fill" size:24 radius:7 iconSize:12];
    logo.gradient = ^NSArray<NSColor *> *{ return CCTheme.accentGradient; };
    logo.icon.role = CCRoleOnAccent;
    CCLabel *name = [CCLabel text:@"DriveSync" size:14.5 weight:NSFontWeightSemibold role:CCRoleText];
    NSStackView *brand = CCHStack(@[ logo, name ], 10);
    [bar addSubview:brand];
    _themeButton = [CCButton buttonWithStyle:CCButtonIcon title:nil symbol:CCTheme.isDark ? @"moon" : @"sun.max"];
    _themeButton.symbolSize = 15;
    _themeButton.iconView.wantsLayer = YES;
    _themeButton.toolTip = L(@"Тема");
    _themeButton.onClick = ^{
        DSSettings *s = M().settings;
        s.theme = CCTheme.isDark ? @"light" : @"dark";
        [M() saveSettings];
        [CCTheme applyMode:s.theme];
    };
    [bar addSubview:_themeButton];
    [NSLayoutConstraint activateConstraints:@[
        [brand.leadingAnchor constraintEqualToAnchor:bar.leadingAnchor constant:86],
        [brand.centerYAnchor constraintEqualToAnchor:bar.centerYAnchor],
        [_themeButton.trailingAnchor constraintEqualToAnchor:bar.trailingAnchor constant:-18],
        [_themeButton.centerYAnchor constraintEqualToAnchor:bar.centerYAnchor],
    ]];
    return bar;
}

- (NSView *)buildSidebar {
    NSView *sidebar = CCAuto([CCFlippedView new]);
    NSArray *symbols = @[ @"folder", @"list.bullet.rectangle", @"gearshape" ];
    NSArray *titles = @[ L(@"Папки"), L(@"Журнал"), L(@"Настройки") ];
    NSMutableArray *items = [NSMutableArray array];
    for (NSInteger i = 0; i < DSPageCount; i++) {
        DSNavItem *item = [[DSNavItem alloc] initWithSymbol:symbols[i] title:titles[i]];
        __weak DSWindowController *weak = self;
        item.onClick = ^{ [weak showPage:(DSPage)i]; };
        [items addObject:item];
    }
    _navItems = items;
    NSStackView *nav = CCVStack(items, 3);
    for (NSView *item in items) [item.widthAnchor constraintEqualToAnchor:nav.widthAnchor].active = YES;
    [sidebar addSubview:nav];

    _indicator = [[CCBox alloc] initWithFrame:NSZeroRect];
    _indicator.translatesAutoresizingMaskIntoConstraints = NO;
    _indicator.radius = 2;
    _indicator.gradient = ^NSArray<NSColor *> *{ return CCTheme.accentGradient; };
    _indicator.layer.shadowOpacity = 0.8;
    _indicator.layer.shadowRadius = 6;
    _indicator.layer.shadowOffset = CGSizeZero;
    [sidebar addSubview:_indicator];
    _indicatorTop = [_indicator.topAnchor constraintEqualToAnchor:nav.topAnchor constant:4.5];

    // The sync card: what is happening, and the way to start or stop it.
    _statusIcon = [CCIcon symbol:@"checkmark.circle" size:14 weight:NSFontWeightRegular role:CCRoleAccent];
    _spinner = [[CCSpinner alloc] initWithDiameter:14 lineWidth:2 sweep:270 period:0.9];
    _spinner.hidden = YES;
    _statusTitle = [CCLabel text:@"" size:13 weight:NSFontWeightSemibold role:CCRoleText];
    NSStackView *top = CCHStack(@[ _statusIcon, _spinner, _statusTitle, CCSpacer() ], 8);
    _statusDetail = [CCLabel text:@"" size:11.5 weight:NSFontWeightRegular role:CCRoleMuted];
    _statusDetail.lineBreakMode = NSLineBreakByTruncatingMiddle;
    [_statusDetail setContentCompressionResistancePriority:NSLayoutPriorityDefaultLow forOrientation:NSLayoutConstraintOrientationHorizontal];
    _bar = [CCSmoothBar new];
    _bar.duration = 300;
    _bar.fillGradient = ^NSArray<NSColor *> *{ return CCTheme.accentGradient; };
    CCSize(_bar, 0, 5);
    _sessionLabel = Caption(@"");
    _syncButton = [CCButton buttonWithStyle:CCButtonPrimary title:L(@"Синхронизировать") symbol:nil];
    _syncButton.padding = NSEdgeInsetsMake(9, 14, 9, 14);
    _syncButton.fontSize = 13.5;
    __weak DSWindowController *weak = self;
    _syncButton.onClick = ^{
        if (M().running) [M() stop];
        else [M() syncAll];
        [weak refresh];
    };
    NSStackView *card = CCVStack(@[ top, _statusDetail, _bar, _sessionLabel, _syncButton ], 0);
    [card setCustomSpacing:6 afterView:top];
    [card setCustomSpacing:10 afterView:_statusDetail];
    [card setCustomSpacing:8 afterView:_bar];
    [card setCustomSpacing:12 afterView:_sessionLabel];
    for (NSView *v in @[ top, _statusDetail, _bar, _syncButton ]) [v.widthAnchor constraintEqualToAnchor:card.widthAnchor].active = YES;
    CCCard *statusCard = [CCCard card];
    statusCard.radius = 16;
    [statusCard addSubview:card];
    CCPin(card, statusCard, NSEdgeInsetsMake(14, 16, 14, 16));
    [sidebar addSubview:statusCard];

    [NSLayoutConstraint activateConstraints:@[
        [nav.topAnchor constraintEqualToAnchor:sidebar.topAnchor constant:4],
        [nav.leadingAnchor constraintEqualToAnchor:sidebar.leadingAnchor constant:12],
        [nav.trailingAnchor constraintEqualToAnchor:sidebar.trailingAnchor constant:-12],
        _indicatorTop,
        [_indicator.leadingAnchor constraintEqualToAnchor:sidebar.leadingAnchor constant:4],
        [_indicator.widthAnchor constraintEqualToConstant:4],
        [_indicator.heightAnchor constraintEqualToConstant:22],
        [statusCard.leadingAnchor constraintEqualToAnchor:sidebar.leadingAnchor constant:16],
        [statusCard.trailingAnchor constraintEqualToAnchor:sidebar.trailingAnchor constant:-16],
        [statusCard.bottomAnchor constraintEqualToAnchor:sidebar.bottomAnchor constant:-14],
    ]];
    return sidebar;
}

- (void)observe {
    NSNotificationCenter *c = NSNotificationCenter.defaultCenter;
    __weak DSWindowController *weak = self;
    [c addObserverForName:DSModelDidChangeNotification object:nil queue:nil usingBlock:^(NSNotification *n) { [weak refresh]; }];
    [c addObserverForName:DSProgressDidChangeNotification object:nil queue:nil usingBlock:^(NSNotification *n) { [weak progress]; }];
    [c addObserverForName:CCThemeDidChangeNotification object:nil queue:nil usingBlock:^(NSNotification *n) { [weak themeChanged]; }];
    [NSDistributedNotificationCenter.defaultCenter addObserverForName:@"AppleInterfaceThemeChangedNotification" object:nil queue:nil
                                                           usingBlock:^(NSNotification *n) {
        dispatch_async(dispatch_get_main_queue(), ^{ [CCTheme systemAppearanceChanged]; });
    }];
    [c addObserverForName:NSViewBoundsDidChangeNotification object:nil queue:nil usingBlock:^(NSNotification *n) {
        NSView *view = n.object;
        if (view.window == weak.window) [weak queueHoverSync];
    }];
    self.window.acceptsMouseMovedEvents = YES;
    _eventMonitor = [NSEvent addLocalMonitorForEventsMatchingMask:NSEventMaskMouseMoved | NSEventMaskScrollWheel | NSEventMaskLeftMouseUp
                                                          handler:^NSEvent *(NSEvent *event) {
        [weak syncHover];
        return event;
    }];
    _wasDark = CCTheme.isDark;
}

- (void)syncHover {
    NSWindow *window = self.window;
    NSView *content = window.contentView;
    NSView *hit = nil;
    NSPoint p = window.mouseLocationOutsideOfEventStream;
    if (window.isKeyWindow && NSPointInRect(p, [content convertRect:content.bounds toView:nil]))
        hit = [content hitTest:[content.superview convertPoint:p fromView:nil]];
    [content cc_syncHover:hit];
}

- (void)queueHoverSync {
    if (_hoverQueued) return;
    _hoverQueued = YES;
    dispatch_async(dispatch_get_main_queue(), ^{
        self->_hoverQueued = NO;
        [self syncHover];
    });
}

- (void)themeChanged {
    [self.window.contentView cc_broadcastTheme];
    self.window.backgroundColor = CCTheme.bg;
    BOOL dark = CCTheme.isDark;
    if (dark != _wasDark) {
        _wasDark = dark;
        _themeButton.symbol = dark ? @"moon" : @"sun.max";
        CCTransformView(_themeButton.iconView, CCXformMake(1, 0, dark ? -180 : 180), 0, nil);
        CCTransformView(_themeButton.iconView, CCXformIdentity(), 500, CCEaseBack(0.5));
    }
    [self refresh];
}

- (void)refresh {
    DSModel *m = M();
    BOOL running = m.running;
    _statusIcon.hidden = running;
    _spinner.hidden = !running;
    if (running) {
        _statusTitle.stringValue = [NSString stringWithFormat:m.pulling ? L(@"Забираю: %@") : L(@"Копирую: %@"), FolderTitle(m.currentFolder)];
    } else if (![m.settings destinationAvailable]) {
        _statusTitle.stringValue = m.settings.destinationRoot.length ? L(@"Диск не подключён") : L(@"Диск не выбран");
        _statusIcon.symbol = @"externaldrive.badge.xmark";
        _statusIcon.role = CCRoleWarning;
        _statusDetail.stringValue = !m.settings.destinationRoot.length ? L(@"Выберите папку на внешнем диске")
                                  : m.settings.autoSync ? L(@"Подключите — обновлю сам") : L(@"Автообновление выключено");
    } else if (!m.settings.ready) {
        // First launch: set up first, nothing is copied until "Start Syncing".
        _statusTitle.stringValue = L(@"Ещё не начато");
        _statusIcon.symbol = @"slider.horizontal.3";
        _statusIcon.role = CCRoleAccent;
        NSInteger n = 0;
        for (DSFolder *f in m.settings.folders) n += f.enabled;
        _statusDetail.stringValue = n ? [NSString stringWithFormat:L(@"Выбрано папок: %ld"), (long)n] : L(@"Отметьте папки в списке");
    } else {
        _statusTitle.stringValue = m.settings.autoSync ? L(@"Слежу за папками") : L(@"Готово");
        _statusIcon.symbol = @"checkmark.circle";
        _statusIcon.role = CCRoleSuccess;
        NSInteger n = 0;
        for (DSFolder *f in m.settings.folders) n += f.enabled;
        _statusDetail.stringValue = n ? [NSString stringWithFormat:L(@"Выбрано папок: %ld"), (long)n] : L(@"Отметьте папки в списке");
    }
    _bar.hidden = !running;
    _syncButton.style = running ? CCButtonDanger : CCButtonPrimary;
    _syncButton.title = running ? L(@"Остановить") : m.settings.ready ? L(@"Синхронизировать") : L(@"Начать");
    NSInteger ticked = 0;
    for (DSFolder *f in m.settings.folders) ticked += f.enabled;
    _syncButton.enabled = running || ([m.settings destinationAvailable] && (m.settings.ready || ticked > 0));
    _sessionLabel.stringValue = m.sessionCopied ? [NSString stringWithFormat:L(@"За этот запуск: %lld файлов, %@"), m.sessionCopied, DSFormatBytes(m.sessionBytes)] : @"";
    _sessionLabel.hidden = !m.sessionCopied;
    for (DSPageView *page in _pages)
        if (!page.hidden) [page refresh];
    [self progress];
}

- (void)progress {
    DSModel *m = M();
    if (m.running) {
        double v = m.totalBytes > 0 ? (double)m.doneBytes / (double)m.totalBytes : 0;
        [_bar setValue:v animated:YES];
        _statusDetail.stringValue = m.currentFile.length ? m.currentFile.lastPathComponent
                                                         : (m.totalBytes ? @"" : L(@"Сравниваю с диском…"));
    }
    DSPageView *page = _pages[_shownPage];
    [page progress];
}

- (void)showPage:(DSPage)page {
    if (page == _shownPage) return;
    BOOL forward = (NSInteger)page >= (NSInteger)_shownPage;
    DSPageView *previous = (NSInteger)_shownPage >= 0 ? _pages[_shownPage] : nil;
    DSPageView *next = _pages[page];
    _shownPage = page;
    M().page = page;
    for (NSUInteger i = 0; i < _navItems.count; i++) _navItems[i].selected = i == (NSUInteger)page;
    [self moveIndicator:previous != nil];
    next.hidden = NO;
    [next refresh];
    [_pageHost addSubview:next positioned:NSWindowAbove relativeTo:nil];
    if (previous) {
        CCSlideIn(next, forward ? 24 : -24, 60);
        previous.hidden = YES;
    }
    [self queueHoverSync];
}

- (void)moveIndicator:(BOOL)animated {
    CGFloat to = 4.5 + (CGFloat)_shownPage * 34;
    [_indicatorTween stop];
    if (!animated) {
        _indicatorTop.constant = to;
        return;
    }
    __weak DSWindowController *weak = self;
    _indicatorTween = [CCTween from:_indicatorTop.constant to:to duration:420 delay:0 ease:CCEaseSpring update:^(double v) {
        DSWindowController *s = weak;
        if (s) s->_indicatorTop.constant = v;
    } completion:nil];
}

- (void)showWindow:(id)sender {
    [super showWindow:sender];
    [_background startDrifting];
}

// ───────────── panels ─────────────

// ───────────── popovers ─────────────

- (void)presentList:(DSListController *)content relativeTo:(NSView *)anchor {
    [_popover close];
    NSPopover *popover = [NSPopover new];
    popover.behavior = NSPopoverBehaviorTransient;
    popover.animates = CCMotionEnabled();
    popover.appearance = [NSAppearance appearanceNamed:CCTheme.isDark ? NSAppearanceNameDarkAqua : NSAppearanceNameAqua];
    popover.contentViewController = content;
    _popover = popover;
    // Open towards the larger part of the window: down from the top half, up from the bottom half.
    NSRect inWindow = [anchor convertRect:anchor.bounds toView:nil];
    BOOL up = NSMidY(inWindow) < NSHeight(anchor.window.contentView.bounds) / 2;
    NSRectEdge top = anchor.isFlipped ? NSRectEdgeMinY : NSRectEdgeMaxY, bottom = anchor.isFlipped ? NSRectEdgeMaxY : NSRectEdgeMinY;
    [popover showRelativeToRect:anchor.bounds ofView:anchor preferredEdge:up ? top : bottom];
}

static CCButton *SmallButton(NSString *title, CCButtonStyle style, void (^action)(void)) {
    CCButton *b = [CCButton buttonWithStyle:style title:title symbol:nil];
    b.padding = NSEdgeInsetsMake(6, 12, 6, 12);
    b.fontSize = 12.5;
    b.onClick = action;
    return b;
}

- (void)showNewerIn:(NSArray<DSFolder *> *)folders relativeTo:(NSView *)anchor {
    if (!folders.count) return;
    __weak DSWindowController *weak = self;
    NSMutableArray *rows = [NSMutableArray array];
    long long count = 0, bytes = 0;
    for (DSFolder *f in folders) {
        count += f.driveNewerCount;
        bytes += f.driveNewerBytes;
        if (folders.count > 1) {
            CCButton *take = SmallButton(L(@"Забрать"), CCButtonGhost, ^{
                DSWindowController *s = weak;
                [s->_popover close];
                [M() pullFolder:f];
            });
            [rows addObject:GroupHeader(FolderTitle(f), [NSString stringWithFormat:@"%@ · %@", CCFormatCount(f.driveNewerCount), DSFormatBytes(f.driveNewerBytes)], take)];
        }
        for (NSDictionary *item in f.driveNewerItems) {
            BOOL newer = [item[@"newer"] boolValue];
            [rows addObject:ListRow(newer ? @"doc.badge.clock" : @"doc.badge.plus", CCRoleMuted, item[@"path"],
                                    newer ? L(@"новее") : L(@"новый"), newer ? DSToneWarning : DSToneAccent,
                                    DSFormatBytes([item[@"size"] doubleValue]))];
        }
        long long more = f.driveNewerCount - (long long)f.driveNewerItems.count;
        if (more > 0) [rows addObject:ListRow(@"ellipsis", CCRoleFaint, [NSString stringWithFormat:L(@"и ещё %@"), CCFormatCount(more)], nil, DSToneMuted, nil)];
        if (!f.driveNewerItems.count && f.driveNewerCount)
            [rows addObject:ListRow(@"arrow.triangle.2.circlepath", CCRoleFaint, L(@"Список появится после следующей проверки"), nil, DSToneMuted, nil)];
    }
    DSListController *c = [DSListController new];
    c.heading = folders.count == 1 ? [NSString stringWithFormat:L(@"Новее на диске — %@"), FolderTitle(folders.firstObject)] : L(@"Новее на диске");
    NSString *here = [M() sourceVolumeOf:folders.firstObject];
    c.note = [NSString stringWithFormat:L(@"%@ · %@. «Новый» — такого файла на %@ нет; «новее» — на %@ старая версия, она уйдёт в корзину."),
              CCFormatCount(count), DSFormatBytes(bytes), here, here];
    c.rows = rows;
    NSMutableArray *buttons = [NSMutableArray array];
    if (folders.count == 1) {
        DSFolder *f = folders.firstObject;
        [buttons addObject:SmallButton(L(@"Показать на диске"), CCButtonGhost, ^{
            [NSWorkspace.sharedWorkspace openURL:[NSURL fileURLWithPath:[M().settings destinationFor:f]]];
        })];
        [buttons addObject:SmallButton([NSString stringWithFormat:L(@"Забрать на %@: %@"), here, CCFormatCount(f.driveNewerCount)], CCButtonPrimary, ^{
            DSWindowController *s = weak;
            [s->_popover close];
            [M() pullFolder:f];
        })];
    } else {
        [buttons addObject:SmallButton([NSString stringWithFormat:L(@"Забрать всё на %@"), here], CCButtonPrimary, ^{
            DSWindowController *s = weak;
            [s->_popover close];
            for (DSFolder *f in folders) [M() pullFolder:f];
        })];
    }
    // Never greyed out during a pass: Take waits in the queue for the pass to end, Show on Drive copies nothing.
    c.buttons = buttons;
    [self presentList:c relativeTo:anchor];
}

- (void)showErrorsIn:(DSFolder *)folder relativeTo:(NSView *)anchor {
    __weak DSWindowController *weak = self;
    NSMutableArray *rows = [NSMutableArray array];
    for (NSString *line in folder.lastErrorList)
        [rows addObject:ListRow(@"exclamationmark.triangle", CCRoleDanger, line, nil, DSToneMuted, nil)];
    long long more = folder.lastErrors - (long long)folder.lastErrorList.count;
    if (more > 0) [rows addObject:ListRow(@"ellipsis", CCRoleFaint, [NSString stringWithFormat:L(@"и ещё %@"), CCFormatCount(more)], nil, DSToneMuted, nil)];
    if (!rows.count) [rows addObject:ListRow(@"info.circle", CCRoleFaint, L(@"Подробности — в журнале"), nil, DSToneMuted, nil)];
    DSListController *c = [DSListController new];
    c.heading = [NSString stringWithFormat:L(@"Не скопировалось — %@"), FolderTitle(folder)];
    c.note = L(@"Остальное на диске. Чаще всего мешает доступ к папке или имя файла, которое не принимает диск.");
    c.rows = rows;
    c.buttons = @[
        SmallButton(L(@"Открыть журнал"), CCButtonGhost, ^{
            DSWindowController *s = weak;
            [s->_popover close];
            [s showPage:DSPageLog];
        }),
        SmallButton(L(@"Повторить попытку"), CCButtonPrimary, ^{
            DSWindowController *s = weak;
            [s->_popover close];
            [M() syncFolder:folder];
        }),
    ];
    [self presentList:c relativeTo:anchor];
}

- (void)showFolderSettings:(DSFolder *)folder relativeTo:(NSView *)anchor {
    DSFolderSettingsController *c = [[DSFolderSettingsController alloc] initWithFolder:folder];
    __weak DSWindowController *weak = self;
    __weak DSFolderSettingsController *weakC = c;
    c.onChooseDestination = ^{ [weak chooseDestinationOf:folder then:^{ [weakC refresh]; }]; };
    c.onCompare = ^{ [weak compareFolder:folder]; };
    [_popover close];
    NSPopover *popover = [NSPopover new];
    popover.behavior = NSPopoverBehaviorSemitransient;
    popover.animates = CCMotionEnabled();
    popover.appearance = [NSAppearance appearanceNamed:CCTheme.isDark ? NSAppearanceNameDarkAqua : NSAppearanceNameAqua];
    popover.contentViewController = c;
    _popover = popover;
    // To the left of the row's button: it stays inside the window and leaves the row itself in sight.
    [popover showRelativeToRect:anchor.bounds ofView:anchor preferredEdge:NSRectEdgeMinX];
}

- (void)compareFolder:(DSFolder *)folder {
    [_popover close];
    DSCompareView *view = [[DSCompareView alloc] initWithFolder:folder];
    DSSheet *sheet = [[DSSheet alloc] initWithContentRect:NSMakeRect(0, 0, 640, 300) styleMask:NSWindowStyleMaskTitled backing:NSBackingStoreBuffered defer:NO];
    sheet.appearance = [NSAppearance appearanceNamed:CCTheme.isDark ? NSAppearanceNameDarkAqua : NSAppearanceNameAqua];
    sheet.backgroundColor = CCTheme.card;
    sheet.contentView = view;
    [sheet setContentSize:view.fittingSize];
    __weak NSWindow *weakSheet = sheet;
    __weak DSWindowController *weak = self;
    view.onClose = ^{ [weak.window endSheet:weakSheet]; };
    _sheet = sheet;
    [self.window beginSheet:sheet completionHandler:^(NSModalResponse r) { [weak sheetClosed]; }];
}

- (void)sheetClosed { _sheet = nil; }

- (void)chooseDestinationOf:(DSFolder *)folder then:(void (^)(void))then {
    DSModel *m = M();
    if (![m.settings destinationAvailable]) {
        NSAlert *alert = [NSAlert new];
        alert.messageText = L(@"Диск не подключён");
        alert.informativeText = L(@"Подключите диск, чтобы выбрать на нём папку.");
        [alert beginSheetModalForWindow:self.window completionHandler:nil];
        return;
    }
    NSOpenPanel *panel = [NSOpenPanel openPanel];
    panel.canChooseDirectories = YES;
    panel.canChooseFiles = NO;
    panel.canCreateDirectories = YES;
    panel.prompt = L(@"Выбрать");
    panel.message = [NSString stringWithFormat:L(@"Папка на диске %@, куда копировать «%@». Её содержимое не трогается, пока не включено зеркало."),
                     m.settings.destinationRoot.lastPathComponent, FolderTitle(folder)];
    NSString *current = [m.settings destinationFor:folder];
    BOOL dir = NO;
    panel.directoryURL = [NSURL fileURLWithPath:[NSFileManager.defaultManager fileExistsAtPath:current isDirectory:&dir] && dir ? current : m.settings.destinationRoot];
    [panel beginSheetModalForWindow:self.window completionHandler:^(NSModalResponse result) {
        if (result != NSModalResponseOK || !panel.URL) return;
        NSString *relative = [M() relativeDestination:panel.URL.path];
        if (!relative) {
            NSAlert *alert = [NSAlert new];
            alert.messageText = [NSString stringWithFormat:L(@"Выберите папку на диске %@"), M().settings.destinationRoot.lastPathComponent];
            alert.informativeText = L(@"Место папки хранится относительно диска, чтобы оно переезжало вместе с ним на другой диск.");
            [alert beginSheetModalForWindow:self.window completionHandler:nil];
            return;
        }
        // The folder's own name at the drive's root is the default: no need to remember it.
        [M() setFolder:folder destination:[relative isEqualToString:folder.name] ? nil : relative];
        if (then) then();
    }];
}

- (void)showDriveMenuFrom:(NSView *)anchor {
    NSMenu *menu = [NSMenu new];
    menu.autoenablesItems = NO;
    DSModel *m = M();
    NSArray *drives = m.drives;
    for (NSDictionary *d in drives) {
        BOOL mounted = [d[@"mounted"] boolValue];
        NSString *title = mounted ? [NSString stringWithFormat:L(@"%@ — свободно %@"), d[@"name"], DSFormatBytes([d[@"free"] doubleValue])]
                                  : [NSString stringWithFormat:L(@"%@ — не подключён"), d[@"path"]];
        NSMenuItem *item = [[NSMenuItem alloc] initWithTitle:title action:@selector(pickDrive:) keyEquivalent:@""];
        item.target = self;
        item.representedObject = d[@"path"];
        item.image = [NSImage imageWithSystemSymbolName:mounted ? @"externaldrive.fill" : @"externaldrive" accessibilityDescription:nil];
        NSString *root = m.settings.destinationRoot;
        item.state = [root isEqualToString:d[@"path"]] || [root hasPrefix:[d[@"path"] stringByAppendingString:@"/"]] ? NSControlStateValueOn : NSControlStateValueOff;
        [menu addItem:item];
    }
    if (!drives.count) {
        NSMenuItem *none = [[NSMenuItem alloc] initWithTitle:L(@"Внешних дисков не видно") action:nil keyEquivalent:@""];
        none.enabled = NO;
        [menu addItem:none];
    }
    [menu addItem:NSMenuItem.separatorItem];
    NSMenuItem *other = [[NSMenuItem alloc] initWithTitle:L(@"Другая папка…") action:@selector(chooseDestination) keyEquivalent:@""];
    other.target = self;
    [menu addItem:other];
    [menu popUpMenuPositioningItem:nil atLocation:NSMakePoint(0, anchor.isFlipped ? NSHeight(anchor.bounds) + 4 : -4) inView:anchor];
}

- (void)pickDrive:(NSMenuItem *)item {
    NSString *path = item.representedObject;
    if (![path isEqualToString:M().settings.destinationRoot]) [M() setDestination:path];
}

- (void)chooseSourceRoot {
    NSOpenPanel *panel = [NSOpenPanel openPanel];
    panel.canChooseDirectories = YES;
    panel.canChooseFiles = NO;
    panel.prompt = L(@"Выбрать");
    panel.message = L(@"Папка, подпапки которой предлагать в списке «Что копировать»");
    panel.directoryURL = [NSURL fileURLWithPath:[M() sourceFolder]];
    [panel beginSheetModalForWindow:self.window completionHandler:^(NSModalResponse result) {
        if (result == NSModalResponseOK && panel.URL) [M() setSourceRoot:panel.URL.path];
    }];
}

- (void)exportSettings {
    NSSavePanel *panel = [NSSavePanel savePanel];
    panel.nameFieldStringValue = L(@"Настройки DriveSync.json");
    panel.allowedContentTypes = @[ UTTypeJSON ];
    panel.message = L(@"Файл со всеми настройками: его можно импортировать здесь или на другом компьютере");
    [panel beginSheetModalForWindow:self.window completionHandler:^(NSModalResponse result) {
        if (result != NSModalResponseOK || !panel.URL) return;
        NSError *error;
        if (![M() exportSettingsTo:panel.URL.path error:&error]) [[NSAlert alertWithError:error] beginSheetModalForWindow:self.window completionHandler:nil];
    }];
}

- (void)importSettings {
    NSOpenPanel *panel = [NSOpenPanel openPanel];
    panel.allowedContentTypes = @[ UTTypeJSON ];
    panel.prompt = L(@"Импортировать");
    panel.message = L(@"Файл настроек DriveSync — экспортированный здесь или на другом компьютере");
    [panel beginSheetModalForWindow:self.window completionHandler:^(NSModalResponse result) {
        if (result != NSModalResponseOK || !panel.URL) return;
        NSString *path = panel.URL.path;
        dispatch_async(dispatch_get_main_queue(), ^{
            NSAlert *alert = [NSAlert new];
            alert.messageText = L(@"Заменить текущие настройки?");
            alert.informativeText = L(@"Диск, папки, их места и режимы, исключения и тема станут как в файле. Файлы на компьютере и диске не трогаются. Чтобы вернуться, сначала сделайте экспорт текущих.");
            [alert addButtonWithTitle:L(@"Заменить")];
            [alert addButtonWithTitle:L(@"Отмена")];
            [alert beginSheetModalForWindow:self.window completionHandler:^(NSModalResponse answer) {
                if (answer != NSAlertFirstButtonReturn) return;
                NSError *error;
                if (![M() importSettingsFrom:path error:&error]) {
                    [[NSAlert alertWithError:error] beginSheetModalForWindow:self.window completionHandler:nil];
                    return;
                }
                [CCTheme applyMode:M().settings.theme];
            }];
        });
    }];
}

- (void)chooseFolderToAdd {
    NSOpenPanel *panel = [NSOpenPanel openPanel];
    panel.canChooseDirectories = YES;
    panel.canChooseFiles = NO;
    panel.canCreateDirectories = NO;
    panel.prompt = L(@"Добавить");
    panel.message = [NSString stringWithFormat:L(@"Папка на %@, которую копировать на %@"), [M() homeVolume], [M() driveVolume]];
    panel.directoryURL = [NSURL fileURLWithPath:[M() sourceFolder]];
    panel.showsHiddenFiles = YES;
    [panel beginSheetModalForWindow:self.window completionHandler:^(NSModalResponse result) {
        if (result == NSModalResponseOK && panel.URL) [M() addFolder:panel.URL.path];
    }];
}

- (void)chooseDestination {
    NSOpenPanel *panel = [NSOpenPanel openPanel];
    panel.canChooseDirectories = YES;
    panel.canChooseFiles = NO;
    panel.canCreateDirectories = YES;
    panel.prompt = L(@"Выбрать");
    panel.message = L(@"Папка на внешнем диске, куда класть копии");
    panel.directoryURL = [NSURL fileURLWithPath:@"/Volumes"];
    [panel beginSheetModalForWindow:self.window completionHandler:^(NSModalResponse result) {
        if (result == NSModalResponseOK && panel.URL) [M() setDestination:panel.URL.path];
    }];
}

// ───────────── screenshots ─────────────

typedef CGImageRef (*CreateWindowImage)(CGRect, CGWindowListOption, CGWindowID, CGWindowImageOption);

/// The window (and an image laid over it) drawn on white with margins and a soft shadow: for README pictures of
/// popovers and sheets that reach past the window.
static CGImageRef WhitePage(CGImageRef window, NSRect windowFrame, NSRect page, CGFloat scale, CGImageRef over, NSRect overFrame) {
    size_t width = (size_t)ceil(NSWidth(page) * scale), height = (size_t)ceil(NSHeight(page) * scale);
    CGColorSpaceRef space = CGColorSpaceCreateWithName(kCGColorSpaceSRGB);
    CGContextRef c = CGBitmapContextCreate(NULL, width, height, 8, 0, space, kCGImageAlphaPremultipliedLast);
    CGContextSetRGBFillColor(c, 1, 1, 1, 1);
    CGContextFillRect(c, CGRectMake(0, 0, width, height));
    CGContextSaveGState(c);
    CGColorRef shade = CGColorCreateGenericGray(0, 0.28);
    CGContextSetShadowWithColor(c, CGSizeMake(0, -14 * scale), 36 * scale, shade);
    CGContextDrawImage(c, CGRectMake((NSMinX(windowFrame) - NSMinX(page)) * scale, (NSMinY(windowFrame) - NSMinY(page)) * scale,
                                     CGImageGetWidth(window), CGImageGetHeight(window)), window);
    CGContextRestoreGState(c);
    CGColorRelease(shade);
    if (over)
        CGContextDrawImage(c, CGRectMake((NSMinX(overFrame) - NSMinX(page)) * scale, (NSMinY(overFrame) - NSMinY(page)) * scale,
                                         CGImageGetWidth(over), CGImageGetHeight(over)), over);
    CGImageRef result = CGBitmapContextCreateImage(c);
    CGContextRelease(c);
    CGColorSpaceRelease(space);
    CGImageRelease(window);
    return result;
}

- (void)saveWindowTo:(NSString *)path {
    CreateWindowImage create = (CreateWindowImage)dlsym(RTLD_DEFAULT, "CGWindowListCreateImage");
    if (!create) return;
    // Only this app's own windows: the main one, and the popover's drawn over it where it sits on screen.
    CGImageRef image = create(CGRectNull, kCGWindowListOptionIncludingWindow, (CGWindowID)self.window.windowNumber,
                              kCGWindowImageBoundsIgnoreFraming | kCGWindowImageBestResolution);
    if (!image) return;
    NSWindow *pop = _popover.isShown ? _popover.contentViewController.view.window : nil;
    CGImageRef popImage = pop ? create(CGRectNull, kCGWindowListOptionIncludingWindow, (CGWindowID)pop.windowNumber, kCGWindowImageBestResolution) : NULL;
    if (popImage) {
        // One picture of both on a white page, with room around: the window with a soft shadow, and the popover
        // where it really is, also where it reaches past the window's edge.
        CGFloat scale = CGImageGetWidth(image) / NSWidth(self.window.frame);
        NSRect w = self.window.frame, p = pop.frame;
        CGFloat pw = CGImageGetWidth(popImage) / scale, ph = CGImageGetHeight(popImage) / scale;
        NSRect pi = NSMakeRect(NSMidX(p) - pw / 2, NSMidY(p) - ph / 2, pw, ph);
        NSRect all = NSInsetRect(NSUnionRect(w, pi), -48, -48);
        image = WhitePage(image, w, all, scale, popImage, pi);
        CGImageRelease(popImage);
    }
    NSBitmapImageRep *rep = [[NSBitmapImageRep alloc] initWithCGImage:image];
    [[rep representationUsingType:NSBitmapImageFileTypePNG properties:@{}] writeToFile:path atomically:YES];
    CGImageRelease(image);
}

- (void)captureInto:(NSString *)folder {
    [NSFileManager.defaultManager createDirectoryAtPath:folder withIntermediateDirectories:YES attributes:nil error:nil];
    if ([NSProcessInfo.processInfo.arguments containsObject:@"--popover"]) {
        // The list of files newer on the drive, opened from the drive card, then quit.
        dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(4 * NSEC_PER_SEC)), dispatch_get_main_queue(), ^{
            [self showPage:DSPageFolders];
            [(DSFoldersPage *)self->_pages[DSPageFolders] openNewerForCapture];
        });
        dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(5.5 * NSEC_PER_SEC)), dispatch_get_main_queue(), ^{
            [self saveWindowTo:[folder stringByAppendingPathComponent:@"newer.png"]];
            [NSApp terminate:nil];
        });
        return;
    }
    NSUInteger cmp = [NSProcessInfo.processInfo.arguments indexOfObject:@"--compare"];
    if (cmp != NSNotFound && cmp + 1 < NSProcessInfo.processInfo.arguments.count) {
        NSString *name = NSProcessInfo.processInfo.arguments[cmp + 1];
        dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(4 * NSEC_PER_SEC)), dispatch_get_main_queue(), ^{
            for (DSFolder *f in M().settings.folders) if ([f.name isEqualToString:name]) [self compareFolder:f];
        });
        dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(6 * NSEC_PER_SEC)), dispatch_get_main_queue(), ^{
            CGImageRef sheet = CGWindowListCreateImage(CGRectNull, kCGWindowListOptionIncludingWindow, (CGWindowID)self->_sheet.windowNumber, kCGWindowImageBestResolution);
            CGImageRef win = CGWindowListCreateImage(CGRectNull, kCGWindowListOptionIncludingWindow, (CGWindowID)self.window.windowNumber,
                                                     kCGWindowImageBoundsIgnoreFraming | kCGWindowImageBestResolution);
            CGImageRef image = NULL;
            if (sheet && win) {
                CGFloat scale = CGImageGetWidth(win) / NSWidth(self.window.frame);
                NSRect w = self.window.frame, f = self->_sheet.frame;
                CGFloat sw = CGImageGetWidth(sheet) / scale, sh = CGImageGetHeight(sheet) / scale;
                NSRect si = NSMakeRect(NSMidX(f) - sw / 2, NSMaxY(f) - sh + (sh - NSHeight(f)) / 2, sw, sh);
                image = WhitePage(win, w, NSInsetRect(NSUnionRect(w, si), -48, -48), scale, sheet, si);
                CGImageRelease(sheet);
            }
            if (image) {
                NSBitmapImageRep *rep = [[NSBitmapImageRep alloc] initWithCGImage:image];
                [[rep representationUsingType:NSBitmapImageFileTypePNG properties:@{}] writeToFile:[folder stringByAppendingPathComponent:@"compare.png"] atomically:YES];
                CGImageRelease(image);
            }
            [self.window endSheet:self->_sheet];
            [NSApp terminate:nil];
        });
        return;
    }
    NSUInteger at = [NSProcessInfo.processInfo.arguments indexOfObject:@"--folder-settings"];
    if (at != NSNotFound && at + 1 < NSProcessInfo.processInfo.arguments.count) {
        // One folder's own settings, opened from its row, then quit.
        NSString *name = NSProcessInfo.processInfo.arguments[at + 1];
        dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(4 * NSEC_PER_SEC)), dispatch_get_main_queue(), ^{
            [self showPage:DSPageFolders];
            [(DSFoldersPage *)self->_pages[DSPageFolders] openFolderSettingsForCapture:name];
        });
        if ([NSProcessInfo.processInfo.arguments containsObject:@"--mirror"])
            dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(5 * NSEC_PER_SEC)), dispatch_get_main_queue(), ^{
                id c = self->_popover.contentViewController;
                if ([c isKindOfClass:DSFolderSettingsController.class]) [(DSFolderSettingsController *)c chooseMirror:YES];
            });
        dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(6.5 * NSEC_PER_SEC)), dispatch_get_main_queue(), ^{
            [self saveWindowTo:[folder stringByAppendingPathComponent:@"folder-settings.png"]];
            [NSApp terminate:nil];
        });
        return;
    }
    NSArray *names = @[ @"folders", @"log", @"settings" ];
    for (NSInteger i = 0; i < DSPageCount; i++) {
        dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)((4 + i * 1.2) * NSEC_PER_SEC)), dispatch_get_main_queue(), ^{
            [self showPage:(DSPage)i];
        });
        dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)((5 + i * 1.2) * NSEC_PER_SEC)), dispatch_get_main_queue(), ^{
            [self saveWindowTo:[folder stringByAppendingPathComponent:[names[i] stringByAppendingString:@".png"]]];
            if (i == DSPageCount - 1) [NSApp terminate:nil];
        });
    }
}

@end
