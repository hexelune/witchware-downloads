/* C | Orbitals.exe | SwitchRecomp Win64 | UE5, minor version unverified */
#ifndef SWR_NATIVE_LAN_H
#define SWR_NATIVE_LAN_H
int native_lan_install(void);
int native_lan_check(void);
void native_lan_tick(void);
int native_lan_finished(int camera);
void native_lan_stop(void);
void native_lan_story_read(unsigned movie);
#endif
