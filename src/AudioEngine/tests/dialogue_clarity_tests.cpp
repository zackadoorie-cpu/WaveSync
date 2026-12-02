#include "dsp/dialogue_clarity.h"
#include <iostream>
#include <vector>
#include <limits>
#include <stdexcept>
using wavesync::dsp::DialogueClarity;
void check(bool b,const char* m){if(!b)throw std::runtime_error(m);}
double response(unsigned rate,double hz){
    DialogueClarity d;d.configure(rate,1);
    std::vector<float> v(rate);
    for(unsigned i=0;i<rate;++i)v[i]=.5f*std::sin(2*std::numbers::pi*hz*i/rate);
    d.process(v.data(),v.size(),true);
    double a=0,b=0;
    for(unsigned i=rate/2;i<rate;++i){a+=v[i]*v[i];double x=.5*std::sin(2*std::numbers::pi*hz*i/rate);b+=x*x;}
    return std::sqrt(a/b);
}
int main(){try{
    for(unsigned rate:{8000u,44100u,48000u,96000u,384000u}){
        check(response(rate,1200)>response(rate,40)*1.15,"speech relative to bass");
        if(rate>=44100)check(response(rate,1200)>response(rate,12000)*1.15,"speech relative to extreme treble");
        DialogueClarity d;d.configure(rate,2);
        std::vector<float> v(rate*2,.7f);auto original=v;
        d.process(v.data(),rate,false);check(v==original,"exact bypass");
        for(unsigned i=0;i<rate;++i){v[2*i]=i%2?1.f:-1.f;v[2*i+1]=0;}
        d.process(v.data(),rate,true);
        for(unsigned i=0;i<rate;++i){check(std::isfinite(v[2*i])&&std::abs(v[2*i])<=1.00001f,"bounded output");check(v[2*i+1]==0,"channel isolation");}
        v[0]=std::numeric_limits<float>::quiet_NaN();d.process(v.data(),1,true);check(std::isfinite(v[0]),"invalid sample guarded");
        d.process(v.data(),rate,false);v=original;d.process(v.data(),rate,false);check(v==original,"bypass after transition");
        d.reset();v=original;d.process(v.data(),rate,false);check(v==original,"reset bypass");
    }
    std::cout<<"Dialogue clarity tests passed\n";
}catch(const std::exception& e){std::cerr<<e.what()<<"\n";return 1;}}
