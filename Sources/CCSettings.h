// Stand-in for JuiceDownloader's CCSettings.h: the shared controls only need L() from it. Keys are the Russian
// text; DSStrings.m has the English.
#import <Foundation/Foundation.h>

NS_ASSUME_NONNULL_BEGIN

/// The interface text for a key: the Russian text itself, or its English when macOS does not put Russian first.
NSString *L(NSString *key);
/// Russian is the first language of the user's list. DRIVESYNC_LANG=ru|en overrides it.
BOOL DSRussian(void);

NS_ASSUME_NONNULL_END
