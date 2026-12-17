// The main window, in JuiceDownloader's look: ambient background, title bar, sidebar with the sync card, pages.
#import <Cocoa/Cocoa.h>
#import "DSModel.h"

NS_ASSUME_NONNULL_BEGIN

@interface DSWindowController : NSWindowController <NSWindowDelegate>
- (instancetype)init;
- (void)showPage:(DSPage)page;
- (void)chooseFolderToAdd;
- (void)chooseDestination;
/// A popover listing what the drive has newer than this Mac, in one folder or several, with Take.
- (void)showNewerIn:(NSArray<DSFolder *> *)folders relativeTo:(NSView *)anchor;
/// A popover listing what the folder's last pass could not copy, with Try Again.
- (void)showErrorsIn:(DSFolder *)folder relativeTo:(NSView *)anchor;
/// Lays the Full Disk Access screen over the window until access is on (or "Later"), then runs `then` once.
- (void)askForFullDiskAccess:(nullable void (^)(void))then;
/// A folder's own settings: where it goes on the drive, add or mirror.
- (void)showFolderSettings:(DSFolder *)folder relativeTo:(NSView *)anchor;
/// Drives to pick from: mounted ones, ones used before, another folder.
- (void)showDriveMenuFrom:(NSView *)anchor;
/// What differs between a folder and its copy on the drive; one side made an exact copy of the other.
- (void)compareFolder:(DSFolder *)folder;
- (void)chooseSourceRoot;
- (void)exportSettings;
- (void)importSettings;
/// Writes a PNG of every page into a folder, then quits.
- (void)captureInto:(NSString *)folder;
@end

NS_ASSUME_NONNULL_END
