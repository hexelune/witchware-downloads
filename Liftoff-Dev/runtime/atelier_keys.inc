/* Orbitals PC Recomp. GNU AGPL v3.0 with the additional terms of NOTICE.txt.
   Labels only. All controls continue to come from the live desktop map. */
static void key_caption(char* dst,size_t space,unsigned v){
  const char* s=v==VK_TAB?"Tab":v==VK_BACK?"Backspace":v==VK_CONTROL?"Ctrl":v==VK_SHIFT?"Shift":
    v==VK_RETURN?"Enter":v==VK_SPACE?"Пробел":v==VK_ESCAPE?"Esc":v==VK_LEFT?"←":v==VK_UP?"↑":
    v==VK_RIGHT?"→":v==VK_DOWN?"↓":v==0?"—":NULL;
  if(s)snprintf(dst,space,"%s",s);else snprintf(dst,space,"%c",v);
}
static const unsigned char atelier_order[][4]={{13,12,15,14},{17,16,19,18},{21,20,23,22},{0,1,2,3},{6,7,8,9},{10,11},{4,5},{24,25}};
static void control_row(int row,char* dst,size_t cap){
  dst[0]=0;
  for(int j=0;j<(row<5?4:2);j++){
    char label[32]; key_caption(label,sizeof label,bindings[atelier_order[row][j]]);
    size_t n=strlen(dst);
    if(n<cap)snprintf(dst+n,cap-n,"%s%s",j?"  ":"",label);
  }
}