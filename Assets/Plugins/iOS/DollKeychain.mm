// Tiny Keychain helper for Doll Hunt.
// The Keychain keeps its values even when the app is deleted and installed again,
// so "delete and reinstall" no longer gives new free rounds.
#import <Foundation/Foundation.h>
#import <Security/Security.h>

static NSString* const kService = @"com.faisalalshamsi.dollhunt.rounds";

static NSMutableDictionary* BaseQuery(NSString* key)
{
    NSMutableDictionary* q = [NSMutableDictionary dictionary];
    q[(__bridge id)kSecClass] = (__bridge id)kSecClassGenericPassword;
    q[(__bridge id)kSecAttrService] = kService;
    q[(__bridge id)kSecAttrAccount] = key;
    return q;
}

extern "C" {

// returns a malloc'd UTF-8 string (Unity frees it), or NULL when nothing is saved
char* DollKeychainGet(const char* key)
{
    NSMutableDictionary* q = BaseQuery([NSString stringWithUTF8String:key]);
    q[(__bridge id)kSecReturnData] = @YES;
    q[(__bridge id)kSecMatchLimit] = (__bridge id)kSecMatchLimitOne;
    CFTypeRef result = NULL;
    if (SecItemCopyMatching((__bridge CFDictionaryRef)q, &result) != errSecSuccess || result == NULL) return NULL;
    NSData* data = (__bridge_transfer NSData*)result;
    NSString* s = [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding];
    if (s == nil) return NULL;
    const char* utf8 = [s UTF8String];
    char* copy = (char*)malloc(strlen(utf8) + 1);
    strcpy(copy, utf8);
    return copy;
}

void DollKeychainSet(const char* key, const char* value)
{
    NSString* k = [NSString stringWithUTF8String:key];
    NSData* data = [[NSString stringWithUTF8String:value] dataUsingEncoding:NSUTF8StringEncoding];
    NSMutableDictionary* q = BaseQuery(k);
    OSStatus st = SecItemUpdate((__bridge CFDictionaryRef)q, (__bridge CFDictionaryRef)@{ (__bridge id)kSecValueData: data });
    if (st == errSecItemNotFound)
    {
        q[(__bridge id)kSecValueData] = data;
        q[(__bridge id)kSecAttrAccessible] = (__bridge id)kSecAttrAccessibleAfterFirstUnlock;
        SecItemAdd((__bridge CFDictionaryRef)q, NULL);
    }
}

}
