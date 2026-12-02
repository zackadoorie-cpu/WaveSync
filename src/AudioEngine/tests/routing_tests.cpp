#include "core/routing_policy.h"
#include <iostream>
#include <stdexcept>
using namespace wavesync::routing;
void check(bool b,const char* msg){if(!b)throw std::runtime_error(msg);}
int main(){try{
    check(source_allowed(L"",L"Lenovo",true),"direct source");
    check(source_allowed(L"Cable",L"Cable",true),"managed source");
    check(!source_allowed(L"Cable",L"Lenovo",true),"default switched");
    check(!source_allowed(L"Cable",L"Cable",false),"source disconnected");
    check(!source_allowed(L"",L"",true),"no default");
    check(output_allowed(L"Lenovo",L"Cable",L"Cable"),"Lenovo managed");
    check(!output_allowed(L"Cable",L"Cable",L"Lenovo"),"capture endpoint remains excluded during switch");
    check(!output_allowed(L"Lenovo",L"Cable",L"Lenovo"),"new default excluded during switch");
    check(!output_allowed(L"USB",L"",L"Cable"),"no capture source");
    std::cout<<"Routing policy checks passed\n";
}catch(const std::exception&e){std::cerr<<e.what()<<"\n";return 1;}}
